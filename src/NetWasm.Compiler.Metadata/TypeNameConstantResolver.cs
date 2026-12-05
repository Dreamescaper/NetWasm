// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Metadata;

internal sealed class TypeNameConstantResolver : ITypeNameConstantResolver
{
    private readonly Dictionary<AssemblyIdentity, MetadataAssemblySnapshot> _sources;
    private readonly SerializedTypeNameResolver _names;

    public TypeNameConstantResolver(
        MetadataCompilationSnapshot metadata,
        ITypeDefinitionResolver definitions,
        ITypeIdentityResolver identities,
        AssemblyIdentity coreAssembly)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        _sources = metadata.Assemblies.ToDictionary(assembly => assembly.Identity, assembly => assembly.Metadata);
        _names = new SerializedTypeNameResolver(metadata.Types.ToImmutableDictionary(
            type => (type.Key.Assembly, type.FullName), type => type.Key), definitions, identities, coreAssembly);
    }

    public CliTypeIdentity? Resolve(string name, AssemblyIdentity sourceAssembly)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!_sources.TryGetValue(sourceAssembly, out var source))
        {
            // A method in an assembly the snapshot does not list cannot be reached, but a direct test actor may.
            return null;
        }
        try
        {
            return _names.Resolve(name, source);
        }
        catch (CompilerException)
        {
            // Type.GetType is allowed to miss: the run-time path answers null or throws as throwOnError says.
            return null;
        }
    }
}
