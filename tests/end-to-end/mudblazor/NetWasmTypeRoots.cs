// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.JSInterop;

namespace NetWasm.Logging;

// MudBlazor passes DTOs such as ResizeOptions through JS interop. The browser runtime has no reflection JSON resolver,
// so the sample supplies source-generated metadata for the interop types it uses and composes it ahead of the runtime's
// interop resolver after the host is built.
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Serialization,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(MudBlazor.Services.ResizeOptions))]
internal sealed partial class MudInteropJsonContext : JsonSerializerContext
{
}

internal sealed class MudInteropResolver(IJsonTypeInfoResolver fallback) : IJsonTypeInfoResolver
{
    private readonly IJsonTypeInfoResolver _fallback = fallback;

    private static readonly HashSet<Type> ContextTypes =
    [
        typeof(MudBlazor.Services.ResizeOptions),
        typeof(MudBlazor.Breakpoint),
        typeof(Dictionary<MudBlazor.Breakpoint, int>),
        typeof(int),
        typeof(bool),
    ];

    public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options) =>
        ContextTypes.Contains(type)
            ? MudInteropJsonContext.Default.GetTypeInfo(type)
            : _fallback.GetTypeInfo(type, options);
}

public static class NetWasmTypeRoots
{
    public static void ConfigureJson(IJSRuntime runtime)
    {
        if (JsonRuntimeOptions(runtime) is { } options && options.TypeInfoResolver is { } fallback)
        {
            options.TypeInfoResolver = new MudInteropResolver(fallback);
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_JsonSerializerOptions")]
    private static extern JsonSerializerOptions JsonRuntimeOptions(
        [UnsafeAccessorType("Microsoft.JSInterop.JSRuntime, Microsoft.JSInterop")] object runtime);

    // A closed-world application names the generic instantiations its dependency injection closes at run time. The
    // container registers open services (ILogger<> -> Logger<>, IOptions<> -> UnnamedOptionsManager<>) and calls
    // MakeGenericType for the closed service it resolves; NetWasm keeps the Type values named here, with their public
    // constructors, so the call resolves from the runtime type table. NativeAOT answers the same call from its shared
    // canonical generic code; NetWasm specializes every closed instantiation and has no canonical sharing yet, so the
    // fixture supplies the closed instantiations the container asks for.
    public static void Preserve()
    {
        // ILogger<T> for the services the template's and MudBlazor's constructors ask for.
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.WebAssembly.Hosting.HostedServiceExecutor, Microsoft.AspNetCore.Components.WebAssembly]], Microsoft.Extensions.Logging.Abstractions"), "Logger<HostedServiceExecutor>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.WebAssembly.Rendering.WebAssemblyRenderer, Microsoft.AspNetCore.Components.WebAssembly]], Microsoft.Extensions.Logging.Abstractions"), "Logger<WebAssemblyRenderer>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.WebAssembly.Services.WebAssemblyNavigationManager, Microsoft.AspNetCore.Components.WebAssembly]], Microsoft.Extensions.Logging.Abstractions"), "Logger<WebAssemblyNavigationManager>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Web.ErrorBoundary, Microsoft.AspNetCore.Components.Web]], Microsoft.Extensions.Logging.Abstractions"), "Logger<ErrorBoundary>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Infrastructure.ComponentStatePersistenceManager, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging.Abstractions"), "Logger<ComponentStatePersistenceManager>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Infrastructure.PersistentStateValueProvider, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging.Abstractions"), "Logger<PersistentStateValueProvider>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Routing.Router, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging.Abstractions"), "Logger<Router>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Sections.SectionRegistry, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging.Abstractions"), "Logger<SectionRegistry>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Routing.Tree.TreeRouter, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging.Abstractions"), "Logger<TreeRouter>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.Extensions.Localization.ResourceManagerStringLocalizer, Microsoft.Extensions.Localization]], Microsoft.Extensions.Logging.Abstractions"), "Logger<ResourceManagerStringLocalizer>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[MudBlazor.BrowserViewportService, MudBlazor]], Microsoft.Extensions.Logging.Abstractions"), "Logger<BrowserViewportService>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[MudBlazor.DialogService, MudBlazor]], Microsoft.Extensions.Logging.Abstractions"), "Logger<DialogService>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[MudBlazor.KeyInterceptorService, MudBlazor]], Microsoft.Extensions.Logging.Abstractions"), "Logger<KeyInterceptorService>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[MudBlazor.MudThemeProvider, MudBlazor]], Microsoft.Extensions.Logging.Abstractions"), "Logger<MudThemeProvider>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[MudBlazor.PointerEventsNoneService, MudBlazor]], Microsoft.Extensions.Logging.Abstractions"), "Logger<PointerEventsNoneService>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[MudBlazor.PopoverService, MudBlazor]], Microsoft.Extensions.Logging.Abstractions"), "Logger<PopoverService>");

        // IOptions<T> resolved through AddOptions's IOptions<> -> UnnamedOptionsManager<> registration.
        Require(Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.AspNetCore.Routing.RouteOptions, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Options"), "UnnamedOptionsManager<RouteOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.Extensions.Localization.LocalizationOptions, Microsoft.Extensions.Localization]], Microsoft.Extensions.Options"), "UnnamedOptionsManager<LocalizationOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.Extensions.Logging.LoggerFactoryOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options"), "UnnamedOptionsManager<LoggerFactoryOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[MudBlazor.PopoverOptions, MudBlazor]], Microsoft.Extensions.Options"), "UnnamedOptionsManager<PopoverOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[MudBlazor.Services.ResizeObserverOptions, MudBlazor]], Microsoft.Extensions.Options"), "UnnamedOptionsManager<ResizeObserverOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[MudBlazor.Services.ResizeOptions, MudBlazor]], Microsoft.Extensions.Options"), "UnnamedOptionsManager<ResizeOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[MudBlazor.SnackbarConfiguration, MudBlazor]], Microsoft.Extensions.Options"), "UnnamedOptionsManager<SnackbarConfiguration>");

        // IOptionsMonitor<T>/IOptionsFactory<T>/IOptionsMonitorCache<T>, closed for the options the host and MudBlazor
        // monitor or create.
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsMonitor`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options"), "OptionsMonitor<LoggerFilterOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsCache`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options"), "OptionsCache<LoggerFilterOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.AspNetCore.Routing.RouteOptions, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Options"), "OptionsFactory<RouteOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.Extensions.Localization.LocalizationOptions, Microsoft.Extensions.Localization]], Microsoft.Extensions.Options"), "OptionsFactory<LocalizationOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.Extensions.Logging.LoggerFactoryOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options"), "OptionsFactory<LoggerFactoryOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options"), "OptionsFactory<LoggerFilterOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[MudBlazor.PopoverOptions, MudBlazor]], Microsoft.Extensions.Options"), "OptionsFactory<PopoverOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[MudBlazor.Services.ResizeObserverOptions, MudBlazor]], Microsoft.Extensions.Options"), "OptionsFactory<ResizeObserverOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[MudBlazor.Services.ResizeOptions, MudBlazor]], Microsoft.Extensions.Options"), "OptionsFactory<ResizeOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[MudBlazor.SnackbarConfiguration, MudBlazor]], Microsoft.Extensions.Options"), "OptionsFactory<SnackbarConfiguration>");

        // Blazor resolves its own DotNetObjectReference JSON converter by name; the runtime delegate invoker answers the
        // delegate types the renderer builds at run time.
        Require(Type.GetType("Microsoft.JSInterop.Infrastructure.DotNetObjectReferenceJsonConverter`1[[Microsoft.AspNetCore.Components.RenderTree.WebRenderer+WebRendererInteropMethods, Microsoft.AspNetCore.Components.Web]], Microsoft.JSInterop"), "DotNetObjectReferenceJsonConverter<WebRendererInteropMethods>");
    }

    private static void Require(Type? type, string name)
    {
        if (type is null)
        {
            throw new InvalidOperationException($"The program did not keep the type root {name}.");
        }
    }
}
