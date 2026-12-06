// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// Blazor's router discovers pages through Assembly.ExportedTypes and [Route] attribute queries. A page named nowhere
// statically must still be a runtime type carrying its route attribute.
public sealed class RouteDiscoveryCompilationTests
{
    [Fact]
    public void RoutedComponentsAreEnumerableThroughTheAssemblyAndAttributeShape()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("RouteDiscoveryFixture", """
            using System;
            using Microsoft.AspNetCore.Components;

            namespace Microsoft.AspNetCore.Components
            {
                public interface IComponent { }

                [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
                public sealed class RouteAttribute : Attribute
                {
                    public RouteAttribute(string template) => Template = template;
                    public string Template { get; }
                }
            }

            namespace RouteDiscoveryFixture
            {
                [Route("/")]
                public sealed class Home : IComponent { }

                [Route("/counter")]
                public sealed class Counter : IComponent { }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        var assembly = typeof(EntryPoint).Assembly;
                        var found = 0;
                        var homeTemplate = false;
                        var counterTemplate = false;
                        foreach (var type in assembly.GetExportedTypes())
                        {
                            if (!typeof(IComponent).IsAssignableFrom(type) ||
                                !type.IsDefined(typeof(RouteAttribute), true))
                            {
                                continue;
                            }
                            found++;
                            foreach (var attribute in type.GetCustomAttributes(typeof(RouteAttribute), false))
                            {
                                var template = ((RouteAttribute)attribute).Template;
                                homeTemplate |= template == "/";
                                counterTemplate |= template == "/counter";
                            }
                        }
                        return input + (found == 2 && homeTemplate && counterTemplate ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "RouteDiscoveryFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.None));

        Assert.Contains(result.Program.RuntimeTypes, type =>
            type.CanonicalName.Contains("RouteDiscoveryFixture.Home", StringComparison.Ordinal));
        Assert.Contains(result.Program.RuntimeTypes, type =>
            type.CanonicalName.Contains("RouteDiscoveryFixture.Counter", StringComparison.Ordinal));
        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
