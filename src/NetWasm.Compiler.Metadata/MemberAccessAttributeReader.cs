// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Metadata;

// Reads the trimming annotations that name members a program reaches through reflection: one attribute type on a method
// definition ([DynamicDependency]), or on each generic parameter of a method or type definition
// ([DynamicallyAccessedMembers] on TComponent in OpenComponent<TComponent>).
public sealed class MemberAccessAttributeReader
{
    private readonly Reader _reader;

    public MemberAccessAttributeReader(MetadataCompilationSnapshot metadata,
        ITypeDefinitionResolver definitions, ITypeIdentityResolver identities)
    {
        _reader = new Reader(metadata.Assemblies.ToImmutableDictionary(assembly => assembly.Identity, assembly => assembly.Metadata),
            new MetadataSignatureTypeResolver(new MetadataTypeResolver(definitions), identities));
    }

    public ImmutableArray<CustomAttributeDescriptor> ReadMethod(MethodDefinitionModel method, string attributeName) =>
        _reader.Method(method.Key) is var (source, definition)
            ? _reader.Read(source, definition.GetCustomAttributes(), attributeName)
            : [];

    // The attributes of each generic parameter of the method, in parameter order.
    public ImmutableArray<ImmutableArray<CustomAttributeDescriptor>> ReadMethodGenericParameters(
        MethodDefinitionModel method, string attributeName) =>
        _reader.Method(method.Key) is var (source, definition)
            ? _reader.ReadGenericParameters(source, definition.GetGenericParameters(), attributeName)
            : [];

    // The attributes of each generic parameter of the type, in parameter order.
    public ImmutableArray<ImmutableArray<CustomAttributeDescriptor>> ReadTypeGenericParameters(
        TypeDefinitionModel type, string attributeName)
    {
        var handle = MetadataTokens.Handle(type.Key.MetadataToken);
        if (handle.IsNil || handle.Kind != HandleKind.TypeDefinition ||
            !_reader.Sources.TryGetValue(type.Key.Assembly, out var source) ||
            MetadataTokens.GetRowNumber((TypeDefinitionHandle)handle) > source.Reader.TypeDefinitions.Count)
        {
            return [];
        }
        var definition = source.Reader.GetTypeDefinition((TypeDefinitionHandle)handle);
        return _reader.ReadGenericParameters(source, definition.GetGenericParameters(), attributeName);
    }

    private sealed class Reader(
        ImmutableDictionary<AssemblyIdentity, MetadataAssemblySnapshot> sources,
        IMetadataSignatureTypeResolver signatures) : CustomAttributeDescriptions(signatures)
    {
        public ImmutableDictionary<AssemblyIdentity, MetadataAssemblySnapshot> Sources { get; } = sources;

        public (MetadataAssemblySnapshot Source, MethodDefinition Definition)? Method(EntityKey key)
        {
            var handle = MetadataTokens.Handle(key.MetadataToken);
            if (handle.IsNil || handle.Kind != HandleKind.MethodDefinition ||
                !Sources.TryGetValue(key.Assembly, out var source) ||
                MetadataTokens.GetRowNumber((MethodDefinitionHandle)handle) > source.Reader.MethodDefinitions.Count)
            {
                return null;
            }
            return (source, source.Reader.GetMethodDefinition((MethodDefinitionHandle)handle));
        }

        public ImmutableArray<CustomAttributeDescriptor> Read(MetadataAssemblySnapshot source,
            CustomAttributeHandleCollection attributes, string attributeName) =>
            Describe(source, attributes, new CliGenericContext([], []), attributeName);

        public ImmutableArray<ImmutableArray<CustomAttributeDescriptor>> ReadGenericParameters(
            MetadataAssemblySnapshot source, GenericParameterHandleCollection parameters, string attributeName)
        {
            var results = ImmutableArray.CreateBuilder<ImmutableArray<CustomAttributeDescriptor>>(parameters.Count);
            foreach (var handle in parameters)
            {
                results.Add(Read(source, source.Reader.GetGenericParameter(handle).GetCustomAttributes(), attributeName));
            }
            return results.MoveToImmutable();
        }
    }
}
