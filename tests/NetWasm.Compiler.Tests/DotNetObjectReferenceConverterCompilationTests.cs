// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// Microsoft.JSInterop closes DotNetObjectReferenceJsonConverter<T> at run time with MakeGenericType. A
// DotNetObjectReference<T> the program allocates keeps that closed converter, its constructor and its members.
public sealed class DotNetObjectReferenceConverterCompilationTests
{
    [Fact]
    public void ConstructedReferenceKeepsTheClosedJsonConverter()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("DotNetObjectReferenceFixture", """
            using System;

            namespace Microsoft.JSInterop
            {
                public sealed class DotNetObjectReference<T> where T : class
                {
                    public static DotNetObjectReference<T> Create(T value) => new DotNetObjectReference<T>();
                }
            }

            namespace Microsoft.JSInterop.Infrastructure
            {
                internal sealed class DotNetObjectReferenceJsonConverter<T> where T : class
                {
                    public DotNetObjectReferenceJsonConverter() { }
                    public void Write() { }
                }
            }

            namespace DotNetObjectReferenceFixture
            {
                public sealed class Service { }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        var reference = Microsoft.JSInterop.DotNetObjectReference<Service>.Create(new Service());
                        return input + (reference is not null ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "DotNetObjectReferenceFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        Assert.Contains(result.Program.MethodDescriptors.Values, method =>
            method.Definition.Name == ".ctor" &&
            method.DeclaringType.CanonicalName.Contains("DotNetObjectReferenceJsonConverter", StringComparison.Ordinal) &&
            method.DeclaringType.CanonicalName.Contains("Service", StringComparison.Ordinal));
        Assert.Contains(result.Program.RuntimeTypes, type =>
            type.CanonicalName.Contains("DotNetObjectReferenceJsonConverter", StringComparison.Ordinal) &&
            type.CanonicalName.Contains("Service", StringComparison.Ordinal));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
