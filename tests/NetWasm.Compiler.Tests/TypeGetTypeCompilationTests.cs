// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// A Type.GetType constant names a type the closed-world program never names in code. The compiler resolves the name,
// roots the type and its public constructors, and rewrites the call to the type token; an unresolved constant keeps
// the run-time path and warns.
public sealed class TypeGetTypeCompilationTests
{
    [Fact]
    public void InternalTypeOnlyNamedByStringIsFoundWithItsPublicConstructors()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeGetTypeAssembly", """
            using System;

            namespace TypeGetTypeFixture
            {
                // Internal, and named only by the string below: no code mentions it.
                internal sealed class Hidden
                {
                    public Hidden() { }
                    public Hidden(int value) { if (value != 7) throw new InvalidOperationException(); }
                }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        Type? type = Type.GetType("TypeGetTypeFixture.Hidden");
                        if (type is null) return input;
                        var constructors = type.GetConstructors();
                        var parameterless = type.GetConstructor(Type.EmptyTypes);
                        var withInt = type.GetConstructor(new[] { typeof(int) });
                        object? first = parameterless?.Invoke(null);
                        object? second = withInt?.Invoke(new object[] { 7 });
                        return input
                            + (first is not null && first.GetType() == type ? 1 : 0)
                            + (second is not null && second.GetType() == type ? 2 : 0)
                            + (constructors.Length == 2 ? 4 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "TypeGetTypeFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 7, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void ClosedGenericOnlyNamedByStringIsFoundUnderOz()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeGetTypeAssembly", """
            using System;

            namespace TypeGetTypeFixture
            {
                internal sealed class Box<T> { public Box() { } }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        Type? box = Type.GetType(
                            "TypeGetTypeFixture.Box`1[[System.Int32, NetWasm.CoreLib]], TypeGetTypeAssembly");
                        Type made = typeof(Box<>).MakeGenericType(typeof(int));
                        return input + (box is not null && box == made ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "TypeGetTypeFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.Oz));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void ClosedGenericOnlyNamedByStringIsFoundAndMakeGenericTypeFindsIt()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeGetTypeAssembly", """
            using System;

            namespace TypeGetTypeFixture
            {
                internal sealed class Box<T> { public Box() { } }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        // Box<int> is named only here.
                        Type? box = Type.GetType(
                            "TypeGetTypeFixture.Box`1[[System.Int32, NetWasm.CoreLib]], TypeGetTypeAssembly");
                        Type made = typeof(Box<>).MakeGenericType(typeof(int));
                        return input + (box is not null && box == made ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "TypeGetTypeFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void NestedTypeInsideAnAssemblyQualifiedClosedGenericNameResolves()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeGetTypeAssembly", """
            using System;

            namespace NestedName
            {
                public sealed class Outer { public sealed class Inner { } }
                public sealed class Box<T> { }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        Type? box = Type.GetType(
                            "NestedName.Box`1[[NestedName.Outer+Inner, TypeGetTypeAssembly]], TypeGetTypeAssembly");
                        Type made = typeof(Box<>).MakeGenericType(typeof(Outer.Inner));
                        return input + (box is not null && box == made ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "NestedName.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void UnresolvedConstantKeepsTheRunTimePath()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeGetTypeAssembly", """
            using System;

            namespace TypeGetTypeFixture
            {
                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        int result = 0;
                        try
                        {
                            if (Type.GetType("TypeGetTypeFixture.DoesNotExist") is null) result |= 1;
                        }
                        catch (Exception) { result |= 1; }
                        try { Type.GetType("TypeGetTypeFixture.DoesNotExist", throwOnError: true); }
                        catch (Exception) { result |= 2; }
                        return input + result;
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "TypeGetTypeFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 3, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
