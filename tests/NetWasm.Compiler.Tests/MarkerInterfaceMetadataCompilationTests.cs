// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// Microsoft.JSInterop's resolver asks JsonTypeInfo.CreateJsonTypeInfo for IJSVoidResult, an empty interface with no
// converter. The NetWasm profile answers a marker interface with the object contract so the resolver chain can answer
// a void result without a runtime generic instantiation.
public sealed class MarkerInterfaceMetadataCompilationTests
{
    [Fact]
    public void EmptyInterfaceMetadataIsCreatedWithoutAConverter()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("MarkerInterfaceFixture", """
            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization.Metadata;

            namespace MarkerInterfaceFixture
            {
                public interface IMarker { }

                public sealed class Resolver : IJsonTypeInfoResolver
                {
                    public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options) =>
                        type == typeof(IMarker) ? JsonTypeInfo.CreateJsonTypeInfo(type, options) : null;
                }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        var options = new JsonSerializerOptions { TypeInfoResolver = new Resolver() };
                        return input + (options.TryGetTypeInfo(typeof(IMarker), out var info) && info is not null ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "MarkerInterfaceFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
