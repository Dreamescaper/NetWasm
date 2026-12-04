// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// A reflection query may inspect a kept member's attribute data instead of constructing its attributes. The compiler
// deploys attributes as constructed instances; GetCustomAttributesData exposes their types, and a member whose
// metadata was not kept reports none rather than throwing.
public sealed class CustomAttributeDataCompilationTests
{
    [Fact]
    public void KeptMembersReportTheirAttributeDataAndUnkeptMembersReportNone()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("AttributeDataFixture", """
            using System;
            using System.Diagnostics.CodeAnalysis;

            [AttributeUsage(AttributeTargets.Property | AttributeTargets.Constructor | AttributeTargets.Parameter)]
            public sealed class MarkAttribute : Attribute { public MarkAttribute() { } }

            public sealed class Component
            {
                [Mark] public int Value { get; set; }
                [Mark] public Component([Mark] int value) { Value = value; }
            }

            public static class EntryPoint
            {
                [DynamicDependency(DynamicallyAccessedMemberTypes.PublicProperties |
                    DynamicallyAccessedMemberTypes.PublicConstructors, typeof(Component))]
                public static int Run(int input)
                {
                    int result = 0;
                    var property = typeof(Component).GetProperty("Value");
                    if (property is null) return input + 1000;
                    var propertyData = property.GetCustomAttributesData();
                    if (propertyData.Count == 1 && propertyData[0].AttributeType == typeof(MarkAttribute)) result |= 1;

                    var constructor = typeof(Component).GetConstructor(new[] { typeof(int) });
                    if (constructor is null) return input + 2000;
                    var constructorData = constructor.GetCustomAttributesData();
                    if (constructorData.Count == 1 && constructorData[0].AttributeType == typeof(MarkAttribute))
                        result |= 2;

                    var parameter = constructor.GetParameters()[0];
                    var parameterData = parameter.GetCustomAttributesData();
                    if (parameterData.Count == 1 && parameterData[0].AttributeType == typeof(MarkAttribute))
                        result |= 4;

                    // A member the compiler did not keep reports no attributes, rather than throwing.
                    var unkept = typeof(Component).GetMethod("ToString");
                    if (unkept is null || unkept.GetCustomAttributesData().Count == 0) result |= 8;
                    return input + result;
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(15 + 3, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 3, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
