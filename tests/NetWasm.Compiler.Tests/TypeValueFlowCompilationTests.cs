// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// ILLink keeps the members a Type value names when it reaches [DynamicallyAccessedMembers]. The first NetWasm slice
// follows a Type through locals, fields, arrays and calls, and through a delegate created from a method group.
public sealed class TypeValueFlowCompilationTests
{
    [Fact]
    public void TypeArgumentDirectlyIntoAnAnnotatedParameterKeepsTheConstructor()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeValueDirectFixture", """
            using System;
            using System.Diagnostics.CodeAnalysis;

            namespace TypeValueDirectFixture
            {
                public sealed class Made
                {
                    public int Value;
                    public Made(int value) { Value = value; }
                }

                public static class EntryPoint
                {
                    private static int Construct(
                        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
                    {
                        try
                        {
                            var made = (Made?)Activator.CreateInstance(type, new object[] { 7 });
                            return made is not null && made.Value == 7 ? 1 : 0;
                        }
                        catch (Exception)
                        {
                            return 0;
                        }
                    }

                    public static int Run(int input) => input + Construct(typeof(Made));
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "TypeValueDirectFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void TypeStoredInAnObjectArrayAndStaticFieldThenPassedToAnAnnotatedParameterKeepsTheConstructor()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeValueIndirectFixture", """
            using System;
            using System.Diagnostics.CodeAnalysis;

            namespace TypeValueIndirectFixture
            {
                public sealed class Made
                {
                    public int Value;
                    public Made(int value) { Value = value; }
                }

                public static class EntryPoint
                {
                    private static Type? _saved;

                    private static int Construct(
                        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
                    {
                        try
                        {
                            // The table answers GetConstructors first; the constructor it names is what Invoke runs.
                            if (type.GetConstructors().Length == 0) return 0;
                            var made = (Made?)Activator.CreateInstance(type, new object[] { 9 });
                            return made is not null && made.Value == 9 ? 1 : 0;
                        }
                        catch (Exception)
                        {
                            return 0;
                        }
                    }

                    public static int Run(int input)
                    {
                        object boxed = typeof(Made);
                        object[] array = new object[] { boxed };
                        _saved = (Type)array[0];
                        return input + Construct(_saved);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "TypeValueIndirectFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(4 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 4, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void TypeOfAGenericParameterClosesToTheInstantiation()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeValueGenericFixture", """
            using System;
            using System.Diagnostics.CodeAnalysis;

            namespace TypeValueGenericFixture
            {
                public sealed class Made
                {
                    public int Value;
                    public Made(int value) { Value = value; }
                }

                public static class EntryPoint
                {
                    private static object MakeType<T>() => typeof(T);

                    private static int Construct(
                        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
                    {
                        try
                        {
                            var made = (Made?)Activator.CreateInstance(type, new object[] { 17 });
                            return made is not null && made.Value == 17 ? 1 : 0;
                        }
                        catch (Exception)
                        {
                            return 0;
                        }
                    }

                    public static int Run(int input) => input + Construct((Type)MakeType<Made>());
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "TypeValueGenericFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void ReflectivePropertySetterRoutesATypeIntoTheTargetsAnnotatedProperty()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeValuePropertySetterFixture", """
            using System;
            using System.Diagnostics.CodeAnalysis;

            namespace Microsoft.AspNetCore.Components.Reflection
            {
                public static class PropertySetter
                {
                    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                    public static void SetValue(object target, object value)
                    {
                        GC.KeepAlive(target);
                        GC.KeepAlive(value);
                    }
                }
            }

            namespace TypeValuePropertySetterFixture
            {
                public sealed class Made
                {
                    public int Value;
                    public Made(int value) { Value = value; }
                }

                public sealed class Target
                {
                    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
                    public Type? Layout { get; set; }
                }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        var target = new Target();
                        Microsoft.AspNetCore.Components.Reflection.PropertySetter.SetValue(target, typeof(Made));
                        return input + 1;
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "TypeValuePropertySetterFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        Assert.Contains(result.Program.MethodDescriptors.Values, method =>
            method.Definition.Name == ".ctor" &&
            method.DeclaringType.CanonicalName.Contains("TypeValuePropertySetterFixture.Made"));
        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void TwoDifferentTypesThatMeetAtAJoinAreUnknownAndKeepNoConstructor()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeValueUnknownFixture", """
            using System;
            using System.Diagnostics.CodeAnalysis;

            namespace TypeValueUnknownFixture
            {
                public sealed class First
                {
                    public int Value;
                    public First(int value) { Value = value; }
                }

                public sealed class Second
                {
                    public int Value;
                    public Second(int value) { Value = value; }
                }

                public static class EntryPoint
                {
                    private static int Construct(
                        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
                    {
                        try
                        {
                            var made = Activator.CreateInstance(type, new object[] { 5 });
                            return made is not null ? 1 : 0;
                        }
                        catch (Exception)
                        {
                            return 0;
                        }
                    }

                    public static int Run(int input)
                    {
                        // A non-constant name leaves Type.GetType on its runtime path, so the Type value is unknown to
                        // the compiler and neither constructor is kept merely because a Type flows here.
                        string name = input > 0 ? "TypeValueUnknownFixture.First" : "TypeValueUnknownFixture.Second";
                        try
                        {
                            Type? type = Type.GetType(name);
                            return input + (type is null ? 0 : Construct(type));
                        }
                        catch (Exception)
                        {
                            return input;
                        }
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "TypeValueUnknownFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        Assert.DoesNotContain(result.Program.MethodDescriptors.Values, method =>
            method.Definition.Name == ".ctor" &&
            (method.DeclaringType.CanonicalName.Contains("TypeValueUnknownFixture.First") ||
             method.DeclaringType.CanonicalName.Contains("TypeValueUnknownFixture.Second")));
        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void TypePassedThroughADelegateIntoAnAnnotatedSetterKeepsTheConstructor()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeValueDelegateFixture", """
            using System;
            using System.Diagnostics.CodeAnalysis;

            namespace TypeValueDelegateFixture
            {
                public sealed class Made
                {
                    public int Value;
                    public Made(int value) { Value = value; }
                }

                public sealed class Holder
                {
                    private Type? _value;

                    public void SetValue(
                        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type value) =>
                        _value = value;

                    public Type? Value => _value;
                }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        var holder = new Holder();
                        Action<Type> setter = holder.SetValue;
                        setter(typeof(Made));

                        Type? type = holder.Value;
                        var made = type is null ? null : (Made?)Activator.CreateInstance(type, new object[] { 11 });
                        return input + (made is not null && made.Value == 11 ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "TypeValueDelegateFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(6 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 6, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
