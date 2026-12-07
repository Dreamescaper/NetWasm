// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// An assembly's [assembly: ...] attributes are metadata the closed world can read. A query on an Assembly known only at
// run time becomes a switch over the program's assemblies, each answering as the compile-time lowering would; a query
// on an assembly the compile names (typeof(T).Assembly) is answered at compile time. Both construct the same attribute
// instances, with their constructor arguments.
public sealed class RuntimeAssemblyAttributeQueryCompilationTests
{
    [Fact]
    public void AssemblyAttributesAreAnsweredForARuntimeAssemblyByTypeInterfaceAndAttributeFilters()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("AssemblyAttributeFixture", """
            using System;
            using System.Reflection;

            [assembly: AssemblyAttributeFixture.Marker("hello", 7)]

            namespace AssemblyAttributeFixture
            {
                public interface IMarked
                {
                }

                [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
                public sealed class MarkerAttribute : Attribute, IMarked
                {
                    public MarkerAttribute(string name, int number) { Name = name; Number = number; }
                    public string Name { get; }
                    public int Number { get; }
                }

                [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
                public sealed class OtherAttribute : Attribute
                {
                    public OtherAttribute(string text) { Text = text; }
                    public string Text { get; }
                }

                public class Base
                {
                    public virtual Type Kind => typeof(WithAttributes);
                }

                public sealed class Derived : Base
                {
                    public override Type Kind => typeof(OtherType);
                }

                public sealed class WithAttributes
                {
                }

                public sealed class OtherType
                {
                }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        // The join of two exact types keeps the Type, and so the Assembly, known only at run time.
                        Base receiver = input == 0 ? new Derived() : new Base();
                        Assembly assembly = receiver.Kind.Assembly;

                        var byType = assembly.GetCustomAttributes(typeof(MarkerAttribute), false);
                        var one = assembly.GetCustomAttribute<MarkerAttribute>();
                        var defined = assembly.IsDefined(typeof(MarkerAttribute), false);
                        var missing = assembly.IsDefined(typeof(OtherAttribute), false);
                        var byInterface = assembly.GetCustomAttributes(typeof(IMarked), false);
                        var byAttribute = assembly.GetCustomAttributes(typeof(Attribute), false);
                        var viaStatic = Attribute.GetCustomAttributes(assembly, typeof(MarkerAttribute));

                        var marker = byType.Length == 1 ? byType[0] as MarkerAttribute : null;
                        var ok = (marker is { Name: "hello", Number: 7 })
                            && one is { Name: "hello", Number: 7 }
                            && defined && !missing
                            && byInterface.Length == 1 && byInterface[0] is MarkerAttribute
                            && Array.Exists(byAttribute, value => value is MarkerAttribute)
                            && (viaStatic.Length == 1 && viaStatic[0] is MarkerAttribute);
                        return input + (ok ? 1 : 0);
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "AssemblyAttributeFixture.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.Oz));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }

    [Fact]
    public void AReferencedAssemblysAttributesAreAnsweredForARuntimeAssembly()
    {
        using var assets = TestAssets.Create();
        var library = assets.CompileSource("AttributeLibrary", """
            using System;

            [assembly: AttributeLibrary.LibMarker("lib", 3)]

            namespace AttributeLibrary
            {
                [AttributeUsage(AttributeTargets.Assembly)]
                public sealed class LibMarkerAttribute : Attribute
                {
                    public LibMarkerAttribute(string name, int number) { Name = name; Number = number; }
                    public string Name { get; }
                    public int Number { get; }
                }

                public sealed class LibType
                {
                }
            }
            """);
        var assembly = assets.CompileSource("AttributeConsumer", """
            using System;
            using System.Reflection;

            namespace AttributeConsumer
            {
                public class Base
                {
                    public virtual Type Kind => typeof(WithAttributes);
                }

                public sealed class Derived : Base
                {
                    public override Type Kind => typeof(AttributeLibrary.LibType);
                }

                public sealed class WithAttributes
                {
                }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        Base receiver = (input & 1) == 0 ? new Base() : new Derived();
                        Assembly assembly = receiver.Kind.Assembly;
                        var attributes = assembly.GetCustomAttributes(typeof(AttributeLibrary.LibMarkerAttribute), false);
                        var marker = attributes.Length == 1 ? attributes[0] as AttributeLibrary.LibMarkerAttribute : null;
                        return input + (marker is { Name: "lib", Number: 3 } ? 1 : 0);
                    }
                }
            }
            """, library);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib, library], "AttributeConsumer.EntryPoint", "Run", [],
            Optimization: FinalWasmOptimization.Oz));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(5 + 1, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 5, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
