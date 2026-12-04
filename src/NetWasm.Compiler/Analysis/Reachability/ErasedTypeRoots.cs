// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

// Strategy: an erased generic definition's closed instantiations resolve to its non-generic stand-in. The open
// definition itself stays a generic Type object (a container registers an open service with it) and its
// MakeGenericType returns the stand-in. A container that closes the registration at run time looks the stand-in up by
// reflection: it asks for its public constructors and invokes one. The closure therefore keeps the stand-in as a
// runtime type, with its public instance constructors as member descriptors, and the marker interface's base type
// (ILogger) so an assignability check against the closed marker can compare with it.
internal sealed class ErasedTypeRoots(
    ITypeDefinitionResolver definitions,
    IMethodRepository methods,
    IMethodInstanceResolver instances) : IErasedTypeRoots
{
    public IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Constructors)> Read()
    {
        foreach (var type in CliTypeErasures.RootedTypes)
        {
            TypeDefinitionModel definition;
            try
            {
                definition = definitions.ResolveTypeIdentity(type);
            }
            catch (CompilerException)
            {
                // A stand-in a previous compile installed, which this program does not have.
                continue;
            }
            yield return (type, Constructors(definition, type));
        }
    }

    private ImmutableArray<MethodInstanceModel> Constructors(TypeDefinitionModel definition, CliTypeIdentity type)
    {
        // The erased open definition is kept only as the Type object a container registers; its closed
        // instantiations are the stand-in, whose constructors are rooted instead.
        if (definition.IsInterface || definition.IsAbstract || definition.GenericArity != 0 ||
            type.ContainsGenericParameters)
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
