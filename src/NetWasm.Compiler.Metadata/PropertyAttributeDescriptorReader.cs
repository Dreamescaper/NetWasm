// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Metadata;

// A property's own custom attributes ([Parameter] on a component's property), read in its declaring type's generic
// context, once per property instance.
public sealed class PropertyAttributeDescriptorReader
{
    private readonly Reader _reader;
    private readonly ConcurrentDictionary<string, ImmutableArray<CustomAttributeDescriptor>> _read = new();

    public PropertyAttributeDescriptorReader(MetadataCompilationSnapshot metadata,
        ITypeDefinitionResolver definitions, ITypeIdentityResolver identities)
    {
        _reader = new Reader(metadata.Assemblies.ToImmutableDictionary(assembly => assembly.Identity, assembly => assembly.Metadata),
            new MetadataSignatureTypeResolver(new MetadataTypeResolver(definitions), identities));
    }

    public ImmutableArray<CustomAttributeDescriptor> Read(PropertyInstanceModel property) =>
        _read.GetOrAdd(property.CanonicalName, _ => _reader.Read(property));

    private sealed class Reader(
        ImmutableDictionary<AssemblyIdentity, MetadataAssemblySnapshot> sources,
        IMetadataSignatureTypeResolver signatures) : CustomAttributeDescriptions(signatures)
    {
        public ImmutableArray<CustomAttributeDescriptor> Read(PropertyInstanceModel property)
        {
            var key = property.Definition.Key;
            var handle = MetadataTokens.Handle(key.MetadataToken);
            if (handle.IsNil || handle.Kind != HandleKind.PropertyDefinition || !sources.TryGetValue(key.Assembly, out var source))
            {
                return [];
            }
            var definition = source.Reader.GetPropertyDefinition((PropertyDefinitionHandle)handle);
            return Describe(source, definition.GetCustomAttributes(),
                new CliGenericContext(property.DeclaringType.TypeArguments.IsDefault ? [] : property.DeclaringType.TypeArguments, []));
        }
    }
}
