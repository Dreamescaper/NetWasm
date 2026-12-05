// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// A component binder's pattern, as Blazor's ComponentProperties has it: a Type that reached a parameter annotated with
// [DynamicallyAccessedMembers] lists its properties at run time, reads each one's attributes, and assigns one through
// PropertyInfo.SetValue. The Type here is known only at run time.
public sealed class RuntimePropertyDiscoveryCompilationTests
{
    [Theory]
    [InlineData(WasmTarget.Wasm32)]
    [InlineData(WasmTarget.Wasm64)]
    public void AnnotatedTypeListsPropertiesReadsTheirAttributesAndSetsThem(WasmTarget target)
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("PropertyDiscoveryFixture", Source);
        var result = NetWasmCompiler.Compile(new(assembly, [assets.CoreLib], "PropertyDiscoveryFixture.EntryPoint",
            "Run", [new("run", "PropertyDiscoveryFixture.EntryPoint", "Run")], Target: target,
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
        namespace PropertyDiscoveryFixture;

        [AttributeUsage(AttributeTargets.Property)]
        public sealed class ParameterAttribute : Attribute
        {
            public bool CaptureUnmatchedValues { get; set; }
        }

        public abstract class CascadingBaseAttribute : Attribute { }

        public sealed class CascadingAttribute : CascadingBaseAttribute
        {
            public CascadingAttribute(string name) => Name = name;
            public string Name { get; }
        }

        public abstract class ComponentBase
        {
            protected int Inherited { get; set; }
        }

        public sealed class Child : ComponentBase
        {
            [Parameter] public int Count { get; set; }
            [Parameter(CaptureUnmatchedValues = true)] public object Extra { get; set; }
            [Cascading("theme")] public string Theme { get; set; }
            public int Plain { get; set; }
            private int Hidden { get; set; }
        }

        public static class Renderer
        {
            public static Type Open<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>() => typeof(T);
        }

        public static class EntryPoint
        {
            public static int Run(int input)
            {
                Type type = Pick(input, Renderer.Open<Child>());
                var child = new Child();
                int found = 0;
                foreach (PropertyInfo property in type.GetProperties(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                {
                    found++;
                    ParameterAttribute parameter = null;
                    CascadingBaseAttribute cascading = null;
                    foreach (Attribute attribute in property.GetCustomAttributes())
                    {
                        switch (attribute)
                        {
                            case ParameterAttribute direct: parameter = direct; break;
                            case CascadingBaseAttribute cascaded: cascading = cascaded; break;
                        }
                    }
                    switch (property.Name)
                    {
                        case "Count":
                            if (parameter == null || parameter.CaptureUnmatchedValues || cascading != null) return 1;
                            if (!property.SetMethod.IsPublic) return 2;
                            property.SetValue(child, input);
                            break;
                        case "Extra":
                            if (parameter == null || !parameter.CaptureUnmatchedValues) return 3;
                            break;
                        case "Theme":
                            if (parameter != null || ((CascadingAttribute)cascading).Name != "theme") return 4;
                            if (!property.IsDefined(typeof(CascadingBaseAttribute))) return 5;
                            break;
                        case "Plain":
                        case "Hidden":
                        case "Inherited":
                            if (parameter != null || cascading != null || property.IsDefined(typeof(ParameterAttribute))) return 6;
                            break;
                        default:
                            return 7;
                    }
                }
                if (found != 6) return 100 + found;
                if (type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Length != 4) return 8;
                var count = type.GetProperty("count", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (count == null || count.GetCustomAttribute<ParameterAttribute>() == null) return 9;
                if (type.GetProperty("Missing") != null) return 10;
                return child.Count + 1;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static Type Pick(int input, Type type) => input == 0 ? typeof(object) : type;
        }
        """;
}
