// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Core.GenericConstraints;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

// Strategy: an open generic registration, as Microsoft's dependency injection keeps one
// (ServiceDescriptor(typeof(ILogger<>), typeof(Logger<>))), closes its implementation at run time with
// implementationType.MakeGenericType(serviceType.GenericTypeArguments) and activates it through its public
// constructors. NetWasm cannot create a type at run time, so the closure makes the instantiations such code can ask
// for: for each open definition the program has as a Type object (typeof(Logger<>)) that is a class, and each closed
// type of the same arity the program uses or a reflected type's constructor names as a service (ILogger<Counter>),
// the definition closed over that type's arguments (Logger<Counter>) when it derives from or implements that type,
// with its public constructors kept for reflection.
internal sealed class OpenGenericImplementationRoots(
    ITypeDefinitionResolver definitions,
    ITypeIdentityResolver identities,
    ITypeRelationshipClassifier relationships,
    IClosedGenericConstraintValidator genericConstraints,
    IMethodRepository methodDefinitions,
    IMethodInstanceResolver methods) : IOpenGenericImplementationRoots
{
    // What each closure session has considered. The analyzer's expander outlives a session: a reduction round
    // rebuilds the program with a new session and must be told every instantiation again, while one session's
    // iterations share the work.
    private readonly ConditionalWeakTable<object, HashSet<string>> _considered = new();

    // The instantiations a container can ask for, each with its public instance constructors.
    public IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Constructors)> Read(
        IEnumerable<EntityKey> openDefinitions, IEnumerable<CliTypeIdentity> usedTypes,
        IEnumerable<CliTypeIdentity> reflectedTypes, object scope)
    {
        var considered = _considered.GetOrCreateValue(scope);
        var candidates = usedTypes
            .Concat(ConstructorParameterTypes(reflectedTypes))
            .Where(type => type.Shape == CliTypeShape.GenericInstantiation && !type.ContainsGenericParameters)
            .Distinct()
            .GroupBy(type => type.TypeArguments.Length)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var statsPath = Environment.GetEnvironmentVariable("NETWASM_OPENROOTS_STATS");
        if (statsPath == "1")
        {
            statsPath = "/home/admin/openroots-stats.log";
        }
        var openCount = 0;
        var yieldedByOpen = new Dictionary<string, int>(StringComparer.Ordinal);
        var yieldedInstances = new List<string>();
        foreach (var key in openDefinitions)
        {
            var open = identities.GetTypeIdentity(key);
            // An erased definition closes to its program-supplied stand-in at run time (MakeGenericType); the
            // compiler does not pre-create its closed instantiations.
            if (CliTypeErasures.IsErasedDefinition(open))
            {
                continue;
            }
            var definition = definitions.ResolveTypeIdentity(open);
            if (definition.IsInterface || definition.IsAbstract || definition.IsValueType ||
                !candidates.TryGetValue(definition.GenericArity, out var used))
            {
                continue;
            }
            openCount++;
            foreach (var target in used)
            {
                var instance = CliTypeIdentity.GenericInstantiation(open, target.TypeArguments);
                if (instance.Equals(target) || !considered.Add($"{instance.CanonicalName}|{target.CanonicalName}"))
                {
                    continue;
                }
                bool implements;
                try
                {
                    // The definition's constraints may refuse these arguments, as EnumConverter<T>'s struct,
                    // Enum constraints refuse a serialized fragment type: the run time could not close it either.
                    genericConstraints.Validate(instance);
                    implements = relationships.Classify(instance, target).IsAssignmentCompatible;
                }
                catch (CompilerException)
                {
                    // Type arguments the definition's constraints refuse.
                    continue;
                }
                if (implements && considered.Add(instance.CanonicalName))
                {
                    yieldedByOpen[open.CanonicalName] = yieldedByOpen.GetValueOrDefault(open.CanonicalName) + 1;
                    yieldedInstances.Add(instance.CanonicalName);
                    yield return (instance, Constructors(definition, instance));
                }
            }
        }
        if (!string.IsNullOrEmpty(statsPath))
        {
            var definitions = string.Join("; ", yieldedByOpen
                .OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Take(15)
                .Select(pair => pair.Value + "x " + pair.Key));
            var instances = string.Join("; ", yieldedInstances.Distinct(StringComparer.Ordinal).Take(30));
            try
            {
                System.IO.File.AppendAllText(statsPath,
                    $"OPENROOTS opens={openCount} targets={candidates.Sum(pair => pair.Value.Length)} " +
                    $"yielded={yieldedInstances.Count} distinct={yieldedInstances.Distinct(StringComparer.Ordinal).Count()}" +
                    Environment.NewLine + "  by definition: " + definitions +
                    Environment.NewLine + "  instances: " + instances + Environment.NewLine);
            }
            catch (System.IO.IOException)
            {
                // Diagnostics only.
            }
        }
    }

    // The closed types a service is requested as, beyond the ones some code names: a container reflects over a
    // type's constructors to resolve them, so a component's ILogger<ComponentStatePersistenceManager> exists as a
    // closed type built from the constructor's signature even when no metadata names it whole.
    private IEnumerable<CliTypeIdentity> ConstructorParameterTypes(IEnumerable<CliTypeIdentity> types)
    {
        foreach (var type in types)
        {
            if (type.Shape is not (CliTypeShape.Named or CliTypeShape.GenericInstantiation) ||
                type.ContainsGenericParameters)
            {
                continue;
            }
            TypeDefinitionModel definition;
            try
            {
                definition = definitions.ResolveTypeIdentity(type);
            }
            catch (CompilerException)
            {
                continue;
            }
            foreach (var constructor in definition.Methods
                .Select(methodDefinitions.GetMethod)
                .Where(method => method.Name == ".ctor" && !method.IsStatic))
            {
                foreach (var parameter in constructor.Signature
                    .Substitute(type.TypeArguments, []).ParameterSignatureTypes)
                {
                    var service = parameter.Shape is
                        CliTypeShape.ManagedByReference or CliTypeShape.UnmanagedPointer
                            ? parameter.ElementType!
                            : parameter;
                    if (!service.ContainsGenericParameters)
                    {
                        yield return service;
                    }
                }
            }
        }
    }

    private ImmutableArray<MethodInstanceModel> Constructors(TypeDefinitionModel definition, CliTypeIdentity instance)
    {
        var context = new CliGenericContext(instance.TypeArguments, []);
        return [.. definition.Methods
            .Select(methodDefinitions.GetMethod)
            .Where(method => method.Name == ".ctor" && !method.IsStatic && method.IsPublic)
            .Select(method => methods.ResolveMethodInstance(method.Key.Assembly, method.Key.MetadataToken, method.Name,
                0, context))];
    }
}
