// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// Blazor's JS interop configures JSON options with its own converters and a resolver that answers only those types,
// then serializes an argument list as object[] and deserializes a primitive result. With reflection disabled, the
// runtime supplies the built-in primitive and object[] metadata and creates a converter's own metadata on demand.
public sealed class JsonInteropMetadataCompilationTests
{
    [Fact]
    public void PrimitiveAndObjectArrayMetadataAreBuiltWithoutReflection()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("JsonInteropMetadataFixture", """
            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using System.Text.Json.Serialization.Metadata;

            namespace JsonInteropMetadataFixture
            {
                public sealed class Token { public string Value = ""; }

                public sealed class TokenConverter : JsonConverter<Token>
                {
                    public override Token? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
                        => new Token { Value = reader.GetString() ?? "" };

                    public override void Write(Utf8JsonWriter writer, Token value, JsonSerializerOptions options)
                        => writer.WriteStringValue(value.Value);
                }

                // The shape of Microsoft.JSInterop's resolver: answer only the types its converters own, with
                // JsonTypeInfo.CreateJsonTypeInfo, and leave everything else to the runtime.
                public sealed class ConverterResolver : IJsonTypeInfoResolver
                {
                    public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
                    {
                        foreach (JsonConverter converter in options.Converters)
                        {
                            if (converter.CanConvert(type))
                            {
                                return JsonTypeInfo.CreateJsonTypeInfo(type, options);
                            }
                        }
                        return null;
                    }
                }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        var options = new JsonSerializerOptions { TypeInfoResolver = new ConverterResolver() };
                        options.Converters.Add(new TokenConverter());

                        Token? token = JsonSerializer.Deserialize<Token>("\"made\"", options);
                        string written = JsonSerializer.Serialize(token, options);
                        string primitive = JsonSerializer.Serialize("value", options);
                        string arguments = JsonSerializer.Serialize(new object?[] { "value", 7 }, options);
                        return input + (token is not null
                            && token.Value == "made"
                            && written == "\"made\""
                            && primitive == "\"value\""
                            && arguments == "[\"value\",7]" ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "JsonInteropMetadataFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
