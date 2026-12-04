// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

// A reached Type.GetType("...") keeps the named type as a runtime and constructed type (the instruction analyzer adds
// them) and, as the option-2 rule for Type values says, its public instance constructors as method descriptors: the
// caller usually reflects over the result, and the compiler does not follow a Type parameter's annotation back to the
// strings that reach it. An open generic definition is kept as the definition; its closed instantiations are named by
// their own closed string or closed at run time.
internal sealed class TypeNameRoots(
    ITypeDefinitionResolver definitions,
    IMethodRepository methods,
    IMethodInstanceResolver instances) : ITypeNameRoots
{
    public IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Constructors)> Read(
        IEnumerable<CliTypeIdentity> types)
    {
        foreach (var type in types.Distinct())
        {
            TypeDefinitionModel definition;
            try
            {
                definition = definitions.ResolveTypeIdentity(type);
            }
            catch (CompilerException)
            {
                continue;
            }
            yield return (type, Constructors(definition, type));
        }
    }

    private ImmutableArray<MethodInstanceModel> Constructors(TypeDefinitionModel definition, CliTypeIdentity type)
    {
        // An open definition is kept as the definition only; a closed instantiation keeps its public
        // constructors, substituted over its arguments. An array, pointer or by-reference type has none of its own.
        if (type.Shape is not (CliTypeShape.Named or CliTypeShape.GenericInstantiation or CliTypeShape.Primitive) ||
            definition.IsInterface || definition.IsAbstract || type.ContainsGenericParameters ||
            type.Shape == CliTypeShape.Named && definition.GenericArity != 0)
        {
            return [];
        }
        var context = new CliGenericContext(type.TypeArguments, []);
        return [.. definition.Methods
            .Select(methods.GetMethod)
            .Where(method => method.Name == ".ctor" && !method.IsStatic && method.IsPublic)
            .Select(method => instances.ResolveMethodInstance(method.Key.Assembly, method.Key.MetadataToken, method.Name,
                0, context))];
    }
}
