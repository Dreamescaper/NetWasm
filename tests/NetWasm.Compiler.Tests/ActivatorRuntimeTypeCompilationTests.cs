// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// Activator.CreateInstance(Type, args) constructs through the public constructors a runtime Type keeps. System.Text.Json
// reaches it to build a converter it closed from an attribute's open generic type.
public sealed class ActivatorRuntimeTypeCompilationTests
{
    [Fact]
    public void CreatesThroughAKeptConstructorOfARuntimeType()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("ActivatorRuntimeTypeFixture", """
            using System;

            namespace ActivatorRuntimeTypeFixture
            {
                public sealed class Made
                {
                    public int Value;
                    public Made(int value) { Value = value; }
                }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        Type? type = Type.GetType("ActivatorRuntimeTypeFixture.Made");
                        if (type is null) return input + 100;
                        var made = (Made?)Activator.CreateInstance(type, new object[] { 7 });
                        return input + (made is not null && made.Value == 7 ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "ActivatorRuntimeTypeFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
