// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

// Strategy: the trimming annotations name the properties a reachable method reads through reflection, as ILLink keeps
// them for trimmed and Native AOT applications:
//
// - [DynamicallyAccessedMembers] on a generic parameter of a reachable method or of its declaring type, for the closed
//   type argument the instance has (OpenComponent<[DynamicallyAccessedMembers(All)] TComponent> keeps each component
//   type's properties), and
// - [DynamicDependency(DynamicallyAccessedMemberTypes, Type)] on a reachable method.
//
// The result is one accessor of each named property, which MemberDescriptorPlanner extends to the property and both its
// accessors. A property is named by the flags when its accessors' visibility is: public when either accessor is
// public, as .NET's GetProperties(BindingFlags.Public) finds it. The properties a type inherits are named with it, as
// DynamicallyAccessedMemberTypes keeps a base type's members.
internal sealed class DynamicallyAccessedMemberRoots(
    MetadataCompilationSnapshot metadata,
    ITypeDefinitionResolver definitions,
    IMethodInstanceResolver methods,
    IBaseTypeResolver baseTypes,
    MemberAccessAttributeReader attributes,
    ICustomAttributeValueDecoder values)
{
    private const string DependencyAttribute = "System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute";
    private const string AccessedMembersAttribute = "System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembersAttribute";
    private const DynamicallyAccessedMemberTypes PropertyFlags =
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties;

    private readonly ILookup<EntityKey, PropertyDefinitionModel> _properties = metadata.Assemblies
        .SelectMany(assembly => assembly.Properties.Values)
        .ToLookup(property => property.DeclaringType);
    private readonly ConcurrentDictionary<EntityKey, ImmutableArray<(DynamicallyAccessedMemberTypes, CliTypeIdentity)>>
        _dependencies = new();
    private readonly ConcurrentDictionary<EntityKey, ImmutableArray<DynamicallyAccessedMemberTypes>> _methodParameters = new();
    private readonly ConcurrentDictionary<EntityKey, ImmutableArray<DynamicallyAccessedMemberTypes>> _typeParameters = new();
    private readonly ConcurrentDictionary<(DynamicallyAccessedMemberTypes, CliTypeIdentity), ImmutableArray<MethodInstanceModel>>
        _accessors = new();

    // One accessor of each property the reachable method instance names through its annotations.
    public IEnumerable<MethodInstanceModel> Read(MethodInstanceModel method)
    {
        foreach (var (flags, type) in Dependencies(method.Definition))
        {
            foreach (var accessor in Accessors(flags, type))
            {
                yield return accessor;
            }
        }
        foreach (var accessor in Arguments(MethodParameters(method.Definition), method.MethodArguments)
            .Concat(Arguments(TypeParameters(method.DeclaringType), method.DeclaringType.TypeArguments)))
        {
            yield return accessor;
        }
    }

    private IEnumerable<MethodInstanceModel> Arguments(ImmutableArray<DynamicallyAccessedMemberTypes> parameters,
        ImmutableArray<CliTypeIdentity> arguments)
    {
        for (var index = 0; index < parameters.Length && index < arguments.Length; index++)
        {
            foreach (var accessor in Accessors(parameters[index], arguments[index]))
            {
                yield return accessor;
            }
        }
    }

    private ImmutableArray<(DynamicallyAccessedMemberTypes, CliTypeIdentity)> Dependencies(MethodDefinitionModel method) =>
        _dependencies.GetOrAdd(method.Key, _ => [.. attributes.ReadMethod(method, DependencyAttribute)
            .Where(attribute => attribute.AttributeType.FullName == DependencyAttribute)
            .Select(attribute => values.Decode(attribute).FixedArguments)
            .Where(arguments => arguments.Length == 2 && arguments[0].Value is int && arguments[1].Value is CliTypeIdentity)
            .Select(arguments => ((DynamicallyAccessedMemberTypes)(int)arguments[0].Value!, (CliTypeIdentity)arguments[1].Value!))]);

    private ImmutableArray<DynamicallyAccessedMemberTypes> MethodParameters(MethodDefinitionModel method) =>
        _methodParameters.GetOrAdd(method.Key, _ => Flags(attributes.ReadMethodGenericParameters(method, AccessedMembersAttribute)));

    private ImmutableArray<DynamicallyAccessedMemberTypes> TypeParameters(CliTypeIdentity type)
    {
        if (type.TypeArguments.IsDefaultOrEmpty)
        {
            return [];
        }
        var definition = definitions.ResolveTypeIdentity(type);
        return _typeParameters.GetOrAdd(definition.Key,
            _ => Flags(attributes.ReadTypeGenericParameters(definition, AccessedMembersAttribute)));
    }

    // Each generic parameter's annotation, or none.
    private ImmutableArray<DynamicallyAccessedMemberTypes> Flags(
        ImmutableArray<ImmutableArray<CustomAttributeDescriptor>> parameters) =>
        parameters.All(parameter => parameter.IsEmpty)
            ? []
            : [.. parameters.Select(parameter => parameter
                .Where(attribute => attribute.AttributeType.FullName == AccessedMembersAttribute)
                .Select(attribute => values.Decode(attribute).FixedArguments)
                .Where(arguments => arguments.Length == 1 && arguments[0].Value is int)
                .Aggregate(default(DynamicallyAccessedMemberTypes),
                    (flags, arguments) => flags | (DynamicallyAccessedMemberTypes)(int)arguments[0].Value!))];

    private ImmutableArray<MethodInstanceModel> Accessors(DynamicallyAccessedMemberTypes flags, CliTypeIdentity type)
    {
        var properties = flags & PropertyFlags;
        if (properties == 0 || type.ContainsGenericParameters ||
            type.Shape is not (CliTypeShape.Named or CliTypeShape.GenericInstantiation))
        {
            return [];
        }
        return _accessors.GetOrAdd((properties, type), _ => [.. Resolve(properties, type)]);
    }

    private IEnumerable<MethodInstanceModel> Resolve(DynamicallyAccessedMemberTypes properties, CliTypeIdentity type)
    {
        for (CliTypeIdentity? owner = type; owner is not null; owner = baseTypes.Resolve(owner))
        {
            var context = new CliGenericContext(owner.TypeArguments, []);
            foreach (var property in _properties[definitions.ResolveTypeIdentity(owner).Key])
            {
                var getter = Accessor(property.Getter);
                var setter = Accessor(property.Setter);
                var visibility = getter?.Definition.IsPublic == true || setter?.Definition.IsPublic == true
                    ? DynamicallyAccessedMemberTypes.PublicProperties
                    : DynamicallyAccessedMemberTypes.NonPublicProperties;
                if ((properties & visibility) != 0 && (getter ?? setter) is { } accessor)
                {
                    yield return accessor;
                }

                MethodInstanceModel? Accessor(EntityKey? key) => key is { } entity
                    ? methods.ResolveMethodInstance(entity.Assembly, entity.MetadataToken, property.Name, 0, context)
                    : null;
            }
        }
    }
}
