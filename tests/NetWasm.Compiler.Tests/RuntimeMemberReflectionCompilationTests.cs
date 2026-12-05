// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// Microsoft.Extensions.DependencyInjection's and Microsoft.JSInterop's patterns: a Type that reached a parameter
// annotated with [DynamicallyAccessedMembers] lists its constructors and methods at run time, reads their parameters'
// names, defaults and attributes and the methods' own attributes, and invokes them through ConstructorInfo.Invoke,
// ConstructorInvoker and MethodInfo.Invoke. The Type here is known only at run time.
public sealed class RuntimeMemberReflectionCompilationTests
{
    [Theory]
    [InlineData(WasmTarget.Wasm32)]
    [InlineData(WasmTarget.Wasm64)]
    public void AnnotatedTypeListsConstructorsAndMethodsAndInvokesThem(WasmTarget target)
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("MemberReflectionFixture", Source);
        var result = NetWasmCompiler.Compile(new(assembly, [assets.CoreLib], "MemberReflectionFixture.EntryPoint",
            "Run", [new("run", "MemberReflectionFixture.EntryPoint", "Run")], Target: target,
            WitPath: Path.Combine(assets.Root, "wit", "netwasm-platform-1.0.0"),
            WitWorld: "netwasm:platform/platform@1.0.0"));
        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(42, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 41, target, result.StaticDataEnd));
    }

    private const string Source = """
        using System;
        using System.Diagnostics.CodeAnalysis;
        using System.Reflection;
        using System.Runtime.CompilerServices;
        namespace MemberReflectionFixture;

        [AttributeUsage(AttributeTargets.Parameter)]
        public sealed class KeyedAttribute : Attribute
        {
            public KeyedAttribute(string key) => Key = key;
            public string Key { get; }
        }

        [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
        public sealed class CallableAttribute : Attribute
        {
            public CallableAttribute(string identifier) => Identifier = identifier;
            public string Identifier { get; }
        }

        public sealed class Dependency { public int Value = 20; }

        public sealed class Service
        {
            public readonly int Total;

            public Service() => Total = -1;

            [Callable("preferred")]
            public Service(Dependency dependency, [Keyed("primary")] string name, int extra = 2)
            {
                if (name != "primary") throw new InvalidOperationException();
                Total = dependency.Value + extra;
            }

            [Callable("add")]
            public int Add(int amount) => Total + amount;

            public int Plain() => 0;

            [Callable("fail")]
            public void Fail() => throw new InvalidOperationException("from fail");

            private int Hidden() => 1;
        }

        public static class Container
        {
            public static Type Register<[DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods)] T>() =>
                typeof(T);
        }

        public static class EntryPoint
        {
            public static int Run(int input)
            {
                Type type = Pick(input, Container.Register<Service>());
                var constructors = type.GetConstructors();
                if (constructors.Length != 2) return 100 + constructors.Length;
                ConstructorInfo preferred = null;
                foreach (var constructor in constructors)
                {
                    if (constructor.IsDefined(typeof(CallableAttribute), false)) preferred = constructor;
                }
                if (preferred == null) return 1;
                var parameters = preferred.GetParameters();
                if (parameters.Length != 3 || parameters[0].ParameterType != typeof(Dependency)) return 2;
                if (parameters[1].Name != "name" || parameters[1].Position != 1 || parameters[1].HasDefaultValue) return 3;
                var key = (KeyedAttribute)Attribute.GetCustomAttribute(parameters[1], typeof(KeyedAttribute), false);
                if (key == null || key.Key != "primary") return 4;
                if (!parameters[2].HasDefaultValue || (int)parameters[2].DefaultValue != 2 || !parameters[2].IsOptional) return 5;

                var service = (Service)preferred.Invoke(new object[] { new Dependency(), "primary", parameters[2].DefaultValue });
                if (service.Total != 22) return 6;
                var invoked = (Service)ConstructorInvoker.Create(preferred).Invoke(new Dependency(), "primary", 5);
                if (invoked.Total != 25) return 7;

                MethodInfo add = null;
                int callable = 0;
                foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public))
                {
                    foreach (var attribute in method.GetCustomAttributes<CallableAttribute>(false))
                    {
                        callable++;
                        if (attribute.Identifier == "add") add = method;
                    }
                }
                if (callable != 2 || add == null) return 8;
                if (type.GetMethod("Hidden", BindingFlags.Instance | BindingFlags.Public) != null) return 9;
                if (type.GetMethod("Plain") == null) return 10;

                try
                {
                    type.GetMethod("Fail").Invoke(service, null);
                    return 11;
                }
                catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException) { }
                try
                {
                    add.Invoke(service, new object[] { "wrong" });
                    return 12;
                }
                catch (ArgumentException) { }
                return (int)add.Invoke(service, new object[] { input - 21 }) + 1;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static Type Pick(int input, Type type) => input == 0 ? typeof(object) : type;
        }
        """;
}
