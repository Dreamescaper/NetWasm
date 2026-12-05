// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

#if NETWASM
using System.Text.Json.Nodes;

namespace System.Text.Json.Serialization.Metadata
{
    // The NetWasm profile has no reflection-based metadata source. Built-in simple types do not need one: their
    // converters are stateless and the source generator emits exactly these instances. JavaScript interop is the
    // caller that needs this outside a source-generated context: its resolver supplies metadata only for the types
    // its own converters handle, so a primitive argument or result would otherwise have no metadata at all.
    internal static class JsonBuiltInConverters
    {
        internal static JsonConverter? GetConverter(Type type)
        {
            if (type == typeof(string)) return JsonMetadataServices.StringConverter;
            if (type == typeof(bool)) return JsonMetadataServices.BooleanConverter;
            if (type == typeof(byte)) return JsonMetadataServices.ByteConverter;
            if (type == typeof(sbyte)) return JsonMetadataServices.SByteConverter;
            if (type == typeof(short)) return JsonMetadataServices.Int16Converter;
            if (type == typeof(ushort)) return JsonMetadataServices.UInt16Converter;
            if (type == typeof(int)) return JsonMetadataServices.Int32Converter;
            if (type == typeof(uint)) return JsonMetadataServices.UInt32Converter;
            if (type == typeof(long)) return JsonMetadataServices.Int64Converter;
            if (type == typeof(ulong)) return JsonMetadataServices.UInt64Converter;
            if (type == typeof(char)) return JsonMetadataServices.CharConverter;
            if (type == typeof(float)) return JsonMetadataServices.SingleConverter;
            if (type == typeof(double)) return JsonMetadataServices.DoubleConverter;
            if (type == typeof(decimal)) return JsonMetadataServices.DecimalConverter;
            if (type == typeof(byte[])) return JsonMetadataServices.ByteArrayConverter;
            if (type == typeof(Memory<byte>)) return JsonMetadataServices.MemoryByteConverter;
            if (type == typeof(ReadOnlyMemory<byte>)) return JsonMetadataServices.ReadOnlyMemoryByteConverter;
            if (type == typeof(Guid)) return JsonMetadataServices.GuidConverter;
            if (type == typeof(DateTime)) return JsonMetadataServices.DateTimeConverter;
            if (type == typeof(DateTimeOffset)) return JsonMetadataServices.DateTimeOffsetConverter;
            if (type == typeof(TimeSpan)) return JsonMetadataServices.TimeSpanConverter;
            if (type == typeof(Uri)) return JsonMetadataServices.UriConverter;
            if (type == typeof(Version)) return JsonMetadataServices.VersionConverter;
#if NET
            if (type == typeof(DateOnly)) return JsonMetadataServices.DateOnlyConverter;
            if (type == typeof(TimeOnly)) return JsonMetadataServices.TimeOnlyConverter;
            if (type == typeof(Half)) return JsonMetadataServices.HalfConverter;
            if (type == typeof(Int128)) return JsonMetadataServices.Int128Converter;
            if (type == typeof(UInt128)) return JsonMetadataServices.UInt128Converter;
#endif
#if NET11_0_OR_GREATER
            if (type == typeof(System.Numerics.BFloat16)) return JsonMetadataServices.BFloat16Converter;
            if (type == typeof(System.Numerics.Decimal32)) return JsonMetadataServices.Decimal32Converter;
            if (type == typeof(System.Numerics.Decimal64)) return JsonMetadataServices.Decimal64Converter;
            if (type == typeof(System.Numerics.Decimal128)) return JsonMetadataServices.Decimal128Converter;
#endif
            if (type == typeof(JsonElement)) return JsonMetadataServices.JsonElementConverter;
            if (type == typeof(JsonDocument)) return JsonMetadataServices.JsonDocumentConverter;
            if (type == typeof(JsonNode)) return JsonMetadataServices.JsonNodeConverter;
            if (type == typeof(JsonObject)) return JsonMetadataServices.JsonObjectConverter;
            if (type == typeof(JsonArray)) return JsonMetadataServices.JsonArrayConverter;
            if (type == typeof(JsonValue)) return JsonMetadataServices.JsonValueConverter;
            return null;
        }

        // A built-in converter declares exactly the type it converts, so its JsonTypeInfo<T> is constructed by
        // generic code that is already instantiated for T; no runtime generic instantiation is needed.
        internal static JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            // JavaScript interop serializes an argument list as object[]. Its element metadata is the polymorphic
            // object contract, which the options already supply, and each value resolves its runtime type.
            if (type == typeof(object[]))
            {
                return JsonMetadataServices.CreateArrayInfo<object>(
                    options, new JsonCollectionInfoValues<object[]>());
            }

            return GetConverter(type)?.CreateJsonTypeInfo(options);
        }
    }
}
#endif
