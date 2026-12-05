// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.ComponentModel;
using NetWasm.Compiler.Core;
using NetWasm.TestInfrastructure;

namespace NetWasm.Compiler.Tests;

// A closed-world compiler cannot enumerate the closed instantiations a dependency injection container asks an open
// generic registration for. The logging types are the prototype: the input's NetWasm.Logging.NetWasmLogger erases
// Microsoft.Extensions.Logging.Logger`1, and ILogger<T> becomes a marker interface any ILogger satisfies.
public sealed class TypeErasureCompilationTests
{
    [Theory]
    [InlineData(WasmTarget.Wasm32, FinalWasmOptimization.None)]
    [InlineData(WasmTarget.Wasm32, FinalWasmOptimization.O3)]
    public void ErasedLoggerIsTheProgramsStandInEverywhere(WasmTarget target, FinalWasmOptimization optimization)
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("TypeErasureFixture", """
            using System;
            using Microsoft.Extensions.Logging;
            using NetWasm.Logging;

            namespace Microsoft.Extensions.Logging
            {
                public interface ILogger { string Name { get; } }
                // A memberless covariant marker: every ILogger satisfies it.
                public interface ILogger<T> : ILogger { }
                public sealed class Logger<T> : ILogger<T>
                {
                    public Logger() { }
                    public string Name => "logger";
                }
                public interface ILoggerFactory { }
            }

            namespace NetWasm.Logging
            {
                public sealed class NetWasmLogger : Microsoft.Extensions.Logging.ILogger
                {
                    private readonly Microsoft.Extensions.Logging.ILoggerFactory _factory;
                    public NetWasmLogger(Microsoft.Extensions.Logging.ILoggerFactory factory) { _factory = factory; }
                    public string Name => "netwasm";
                }
            }

            namespace Erasure
            {
                public sealed class Foo { }
                public sealed class Factory : Microsoft.Extensions.Logging.ILoggerFactory { }

                public static class EntryPoint
                {
                    public static int Run(int input)
                    {
                        int result = 0;
                        object logger = new NetWasmLogger(new Factory());
                        // The open definition stays a generic definition (a container registers an open service with
                        // it), but a closed instantiation is the stand-in.
                        if (typeof(Logger<>).IsGenericTypeDefinition && typeof(Logger<>).GetGenericArguments().Length == 1)
                            result |= 1;
                        if (typeof(Logger<Foo>) == typeof(NetWasmLogger)) result |= 2;
                        // A container closes the registration, which returns the stand-in.
                        if (typeof(Logger<>).MakeGenericType(typeof(Foo)) == typeof(NetWasmLogger)) result |= 4;
                        // ILogger<Foo> is satisfied by any ILogger, through IsInstanceOfType and an emitted type test.
                        if (typeof(ILogger<Foo>).IsInstanceOfType(logger)) result |= 8;
                        if (logger is ILogger<Foo>) result |= 16;
                        try
                        {
                            var cast = (ILogger<Foo>)logger;
                            if (cast != null) result |= 32;
                        }
                        catch (InvalidCastException) { }
                        // A container reflects over the stand-in's constructor and invokes it.
                        var constructor = typeof(NetWasmLogger).GetConstructor(new[] { typeof(ILoggerFactory) });
                        if (constructor != null && constructor.Invoke(new object[] { new Factory() }) is NetWasmLogger)
                            result |= 64;
                        return result * 10 + input;
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "Erasure.EntryPoint", "Run", [], Target: target, Optimization: optimization));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(127 * 10 + 3, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 3, target, result.StaticDataEnd));
    }

    // A service registered by a generic method (AddSingleton<ComponentStatePersistenceManager>,
    // Configure<LoggerFilterOptions>) names the type a run-time container closes its open implementation over only
    // as a type argument. The closure keeps that open implementation's closed instantiation as a type table entry,
    // so MakeGenericType finds it.
    [Fact]
    public void OpenImplementationClosesOverAGenericMethodsTypeArgument()
    {
        using var assets = TestAssets.Create();
        var assembly = assets.CompileSource("GenericMethodServiceFixture", """
            using System;
            using System.Runtime.CompilerServices;

            namespace Microsoft.Extensions.DependencyInjection
            {
                // The shape a container's GetRequiredService<T> has, which the compiler reads as a service request.
                public static class ServiceProviderServiceExtensions
                {
                    private static int _calls;
                    [MethodImpl(MethodImplOptions.NoInlining)]
                    public static T GetRequiredService<T>()
                    {
                        _calls++;
                        return default!;
                    }
                }

                public static class ServiceDescriptor
                {
                    private static int _registered;
                    [MethodImpl(MethodImplOptions.NoInlining)]
                    public static object Singleton(Type service, Type implementation)
                    {
                        _registered++;
                        return new object();
                    }
                }
            }

            namespace GenericMethodService
            {
                public interface IService<T> { }
                public sealed class Service<T> : IService<T> { public Service() { } }
                public sealed class Foo { }

                public static class EntryPoint
                {
                    private static Type _service;

                    // The service is named only as a generic DI request's type argument.
                    private static void Register<T>()
                    {
                        _service = typeof(IService<T>);
                        Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                            .GetRequiredService<IService<T>>();
                    }

                    public static int Run(int input)
                    {
                        Register<Foo>();
                        object registration = Microsoft.Extensions.DependencyInjection.ServiceDescriptor
                            .Singleton(typeof(IService<>), typeof(Service<>));
                        // No code names Service<Foo>; the compiler closes the registered Service<> over IService<Foo>.
                        Type made = typeof(Service<>).MakeGenericType(_service.GetGenericArguments());
                        return registration is not null && made != typeof(Service<>) && _service.IsAssignableFrom(made)
                            ? input + 1
                            : input;
                    }
                }
            }
            """);
        var result = NetWasmCompiler.Compile(new CompilerOptions(
            assembly, [assets.CoreLib], "GenericMethodService.EntryPoint", "Run", []));

        CompilerTestSupport.ValidateWithNode(result.ApplicationModule, assets.Directory);
        Assert.Equal(8, CompilerTestSupport.ExecuteWithStandardWasiNode(result.ApplicationModule,
            assets.Directory, 7, WasmTarget.Wasm32, result.StaticDataEnd));
    }
}
