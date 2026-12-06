// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// System.Text.Json's metadata keeps delegates in Delegate fields, so its calls go through the runtime
// Delegate.DynamicInvoke path rather than a statically named delegate type. The runtime handles the common
// object-array shapes those delegates use.
public sealed class DelegateRuntimeDynamicInvokeCompilationTests
{
    [Fact]
    public void ObjectArrayDelegateShapesInvokeThroughTheRuntimePath()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("DelegateRuntimeDynamicInvokeFixture", """
            using System;

            namespace DelegateRuntimeDynamicInvokeFixture
            {
                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        Delegate getter = new Func<object?, object?>(value => value);
                        Delegate setter = new Action<object?, object?>((target, value) => { });
                        Delegate two = new Func<object?, object?, object?>((first, second) => second);
                        Delegate setTwo = new Action<object?, object?, object?>((target, first, second) => { });
                        Delegate boolAction = new Action<bool>(value => { });
                        Delegate intAction = new Action<int>(value => { });

                        setter.DynamicInvoke(new object(), input);
                        boolAction.DynamicInvoke(true);
                        intAction.DynamicInvoke(input);
                        setTwo.DynamicInvoke(new object(), input, input + 1);
                        var result = (int?)getter.DynamicInvoke(input)!;
                        var second = (int?)two.DynamicInvoke(input, input + 1)!;
                        return result == input && second == input + 1 ? input + 1 : input;
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "DelegateRuntimeDynamicInvokeFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
