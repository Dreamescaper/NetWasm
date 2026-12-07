// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// Delegate.DynamicInvoke on a receiver typed Delegate or MulticastDelegate knows the delegate type only at run time.
// The compiler answers it with a switch over the program's supported delegate types, each invoking through
// DelegateMetadata.DynamicInvoke<TDelegate>: arguments convert from object[], the result is returned as it is, and a
// target exception arrives wrapped in TargetInvocationException.
public sealed class RuntimeDelegateDynamicInvokeCompilationTests
{
    [Fact]
    public void ADynamicInvokeOfARuntimeDelegateTypeInvokesTaskResultAndActionShapes()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("RuntimeDelegateInvokeFixture", """
            using System;
            using System.Reflection;
            using System.Threading.Tasks;

            namespace RuntimeDelegateInvokeFixture
            {
                public sealed class Arg
                {
                    public int Value;
                }

                public static class EntryPoint
                {
                    private static int _seen;

                    private static Task Handle(Arg arg)
                    {
                        _seen = arg.Value;
                        return Task.CompletedTask;
                    }

                    private static int Twice(int value) => value * 2;

                    private static void Accept(Arg arg) => _seen = arg.Value;

                    private static int Throw(int value) => throw new InvalidOperationException("handled");

                    public static int Run(int input)
                    {
                        // The task-shaped handler EventCallbackWorkItem's runtime delegate has.
                        Delegate handler = new Func<Arg, Task>(Handle);
                        var task = handler.DynamicInvoke(new object?[] { new Arg { Value = input } });
                        if (task is not Task || _seen != input) return 1;

                        // A value parameter and a value result.
                        Delegate twice = new Func<int, int>(Twice);
                        var doubled = twice.DynamicInvoke(input);
                        if (doubled is not int value || value != input * 2) return 2;

                        // A by-array single argument (params), a reference parameter and a void result.
                        Delegate accept = new Action<Arg>(Accept);
                        var actionResult = accept.DynamicInvoke(new Arg { Value = input + 1 });
                        if (actionResult is not null || _seen != input + 1) return 3;

                        // A target exception is wrapped, as reflection does.
                        Delegate throwing = new Func<int, int>(Throw);
                        try
                        {
                            throwing.DynamicInvoke(input);
                            return 4;
                        }
                        catch (TargetInvocationException exception) when (exception.InnerException is InvalidOperationException { Message: "handled" })
                        {
                        }

                        return input + 1;
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "RuntimeDelegateInvokeFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void AParameterlessActionThroughADelegateReceiverIsAnswered()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("RuntimeDelegateUnsupportedFixture", """
            using System;

            namespace RuntimeDelegateUnsupportedFixture
            {
                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        Delegate value = new Action(() => { });
                        return input + (value.DynamicInvoke() is null ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "RuntimeDelegateUnsupportedFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        // The parameterless Action is one of the supported shapes the switch carries.
        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
