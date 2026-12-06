// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Immutable;
using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// A component's render method opens the components and layouts it names with type tokens, and Blazor's renderer
// instantiates those types by Type. The constructor of a type that appears only as a render token must survive even
// though nothing in C# calls it.
public sealed class RenderTokenRootCompilationTests
{
    [Fact]
    public void ATypeNamedOnlyInARenderMethodKeepsItsPublicConstructor()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("RenderTokenFixture", """
            using System;

            namespace RenderTokenFixture
            {
                public abstract class ComponentBase
                {
                    protected abstract void BuildRenderTree(object builder);
                    public void Render() => BuildRenderTree(null!);
                }

                public sealed class Layout
                {
                }

                public sealed class App : ComponentBase
                {
                    protected override void BuildRenderTree(object builder)
                    {
                        EntryPoint.Keep(typeof(Layout));
                    }
                }

                public static class EntryPoint
                {
                    private static Type? _kept;

                    internal static void Keep(Type type) => _kept = type;

                    public static int Run(int input)
                    {
                        ComponentBase app = new App();
                        app.Render();
                        return input + (_kept == typeof(Layout) ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "RenderTokenFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        Assert.Contains(result.Program.MethodDescriptors.Values, method =>
            method.Definition.Name == ".ctor" &&
            method.DeclaringType.CanonicalName.Contains("RenderTokenFixture.Layout", StringComparison.Ordinal));
        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(6 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 6, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
