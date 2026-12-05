// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Metadata;

// A parameter as metadata declares it: its name, its ParameterAttributes and, where it has one, its constant default
// (Value null with a constant of a class type).
public sealed record ParameterMetadata(string? Name, int Attributes, bool HasConstant, ConstantTypeCode ConstantType,
    object? ConstantValue);

// A property's, method's or parameter's own custom attributes ([Parameter] on a component's property,
// [ActivatorUtilitiesConstructor] on a constructor, [FromKeyedServices] on a parameter), read in the member's declaring
// type's generic context, and a method's parameter metadata, once each.
public sealed class MemberAttributeDescriptorReader
{
    private readonly Reader _reader;
    private readonly ConcurrentDictionary<(string Member, int Position), ImmutableArray<CustomAttributeDescriptor>> _read = new();

    public MemberAttributeDescriptorReader(MetadataCompilationSnapshot metadata,
        ITypeDefinitionResolver definitions, ITypeIdentityResolver identities)
    {
        _reader = new Reader(metadata.Assemblies.ToImmutableDictionary(assembly => assembly.Identity, assembly => assembly.Metadata),
            new MetadataSignatureTypeResolver(new MetadataTypeResolver(definitions), identities));
    }

    public ImmutableArray<CustomAttributeDescriptor> Read(PropertyInstanceModel property) =>
        _read.GetOrAdd((property.CanonicalName, -2), _ => _reader.Read(property.Definition.Key, HandleKind.PropertyDefinition,
            property.DeclaringType, position: null));

    public ImmutableArray<CustomAttributeDescriptor> Read(MethodInstanceModel method) =>
        _read.GetOrAdd((method.CanonicalName, -1), _ => _reader.Read(method.Definition.Key, HandleKind.MethodDefinition,
            method.DeclaringType, position: null));

    // The attributes of the parameter at the 0-based position.
    public ImmutableArray<CustomAttributeDescriptor> ReadParameter(MethodInstanceModel method, int position) =>
        _read.GetOrAdd((method.CanonicalName, position), _ => _reader.Read(method.Definition.Key, HandleKind.MethodDefinition,
            method.DeclaringType, position));

    // The metadata of each of the method's parameters, by position; a parameter without a Param row has a null name.
    public ImmutableArray<ParameterMetadata> ReadParameters(MethodDefinitionModel method, int count) =>
        _reader.Parameters(method.Key, count);

    private sealed class Reader(
        ImmutableDictionary<AssemblyIdentity, MetadataAssemblySnapshot> sources,
        IMetadataSignatureTypeResolver signatures) : CustomAttributeDescriptions(signatures)
    {
        public ImmutableArray<CustomAttributeDescriptor> Read(EntityKey key, HandleKind kind, CliTypeIdentity declaringType,
            int? position)
        {
            var handle = MetadataTokens.Handle(key.MetadataToken);
            if (handle.IsNil || handle.Kind != kind || !sources.TryGetValue(key.Assembly, out var source))
            {
                return [];
            }
            var context = new CliGenericContext(declaringType.TypeArguments.IsDefault ? [] : declaringType.TypeArguments, []);
            CustomAttributeHandleCollection attributes;
            if (kind == HandleKind.PropertyDefinition)
            {
                attributes = source.Reader.GetPropertyDefinition((PropertyDefinitionHandle)handle).GetCustomAttributes();
            }
            else if (position is not { } index)
            {
                attributes = source.Reader.GetMethodDefinition((MethodDefinitionHandle)handle).GetCustomAttributes();
            }
            else if (Parameter(source, (MethodDefinitionHandle)handle, index) is { } parameter)
            {
                attributes = parameter.GetCustomAttributes();
            }
            else
            {
                return [];
            }
            return Describe(source, attributes, context);
        }

        public ImmutableArray<ParameterMetadata> Parameters(EntityKey key, int count)
        {
            var result = new ParameterMetadata[count];
            var handle = MetadataTokens.Handle(key.MetadataToken);
            if (!handle.IsNil && handle.Kind == HandleKind.MethodDefinition && sources.TryGetValue(key.Assembly, out var source))
            {
                foreach (var parameterHandle in source.Reader.GetMethodDefinition((MethodDefinitionHandle)handle).GetParameters())
                {
                    var parameter = source.Reader.GetParameter(parameterHandle);
                    var index = parameter.SequenceNumber - 1;
                    if (index < 0 || index >= count)
                    {
                        continue;
                    }
                    var constantHandle = parameter.GetDefaultValue();
                    var (type, value) = constantHandle.IsNil ? (default(ConstantTypeCode), null) : Constant(source.Reader, constantHandle);
                    result[index] = new(source.Reader.GetString(parameter.Name), (int)parameter.Attributes,
                        !constantHandle.IsNil, type, value);
                }
            }
            for (var index = 0; index < count; index++)
            {
                result[index] ??= new(null, 0, false, default, null);
            }
            return [.. result];
        }

        private static Parameter? Parameter(MetadataAssemblySnapshot source, MethodDefinitionHandle method, int position)
        {
            foreach (var handle in source.Reader.GetMethodDefinition(method).GetParameters())
            {
                var parameter = source.Reader.GetParameter(handle);
                if (parameter.SequenceNumber == position + 1)
                {
                    return parameter;
                }
            }
            return null;
        }

        private static (ConstantTypeCode Type, object? Value) Constant(MetadataReader reader, ConstantHandle handle)
        {
            var constant = reader.GetConstant(handle);
            var blob = reader.GetBlobReader(constant.Value);
            object? value = constant.TypeCode switch
            {
                ConstantTypeCode.Boolean => blob.ReadBoolean(),
                ConstantTypeCode.Char => blob.ReadChar(),
                ConstantTypeCode.SByte => blob.ReadSByte(),
                ConstantTypeCode.Byte => blob.ReadByte(),
                ConstantTypeCode.Int16 => blob.ReadInt16(),
                ConstantTypeCode.UInt16 => blob.ReadUInt16(),
                ConstantTypeCode.Int32 => blob.ReadInt32(),
                ConstantTypeCode.UInt32 => blob.ReadUInt32(),
                ConstantTypeCode.Int64 => blob.ReadInt64(),
                ConstantTypeCode.UInt64 => blob.ReadUInt64(),
                ConstantTypeCode.Single => blob.ReadSingle(),
                ConstantTypeCode.Double => blob.ReadDouble(),
                ConstantTypeCode.String => blob.ReadUTF16(blob.Length),
                _ => null,
            };
            return (constant.TypeCode, value);
        }
    }
}
