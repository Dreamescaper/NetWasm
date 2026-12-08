// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;

namespace NetWasm.Logging;

// The closed generic types the stock Blazor WebAssembly template's dependency injection closes at run time. The
// container registers open services (ILogger<> -> Logger<>, IOptions<> -> UnnamedOptionsManager<>, ...) and calls
// MakeGenericType for the service it resolves; NetWasm keeps the Type values named here, with their public
// constructors, so the call resolves from the runtime type table. NativeAOT answers the same call from its shared
// canonical generic code; NetWasm specializes every closed instantiation and has no canonical sharing yet.
// See ../mudblazor/type-roots.md for how to find and maintain the list.
public static class NetWasmTypeRoots
{
    public static void Preserve()
    {
        // ILogger<T> for the services the Blazor host's constructors ask for.
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.WebAssembly.Hosting.HostedServiceExecutor, Microsoft.AspNetCore.Components.WebAssembly]], Microsoft.Extensions.Logging.Abstractions"), "Logger<HostedServiceExecutor>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.WebAssembly.Rendering.WebAssemblyRenderer, Microsoft.AspNetCore.Components.WebAssembly]], Microsoft.Extensions.Logging.Abstractions"), "Logger<WebAssemblyRenderer>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.WebAssembly.Services.WebAssemblyNavigationManager, Microsoft.AspNetCore.Components.WebAssembly]], Microsoft.Extensions.Logging.Abstractions"), "Logger<WebAssemblyNavigationManager>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Web.ErrorBoundary, Microsoft.AspNetCore.Components.Web]], Microsoft.Extensions.Logging.Abstractions"), "Logger<ErrorBoundary>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Infrastructure.ComponentStatePersistenceManager, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging.Abstractions"), "Logger<ComponentStatePersistenceManager>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Infrastructure.PersistentStateValueProvider, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging.Abstractions"), "Logger<PersistentStateValueProvider>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Routing.Router, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging.Abstractions"), "Logger<Router>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Sections.SectionRegistry, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging.Abstractions"), "Logger<SectionRegistry>");
        Require(Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Routing.Tree.TreeRouter, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging.Abstractions"), "Logger<TreeRouter>");

        // IOptions<T> through AddOptions's IOptions<> -> UnnamedOptionsManager<> registration.
        Require(Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.AspNetCore.Routing.RouteOptions, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Options"), "UnnamedOptionsManager<RouteOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.Extensions.Logging.LoggerFactoryOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options"), "UnnamedOptionsManager<LoggerFactoryOptions>");

        // IOptionsFactory<T>, IOptionsMonitor<T> and IOptionsMonitorCache<T> for the options the host creates or monitors.
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.AspNetCore.Routing.RouteOptions, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Options"), "OptionsFactory<RouteOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.Extensions.Logging.LoggerFactoryOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options"), "OptionsFactory<LoggerFactoryOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options"), "OptionsFactory<LoggerFilterOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsMonitor`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options"), "OptionsMonitor<LoggerFilterOptions>");
        Require(Type.GetType("Microsoft.Extensions.Options.OptionsCache`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options"), "OptionsCache<LoggerFilterOptions>");
    }

    private static void Require(Type? type, string displayName)
    {
        if (type is null)
        {
            throw new InvalidOperationException($"The program did not keep the type root {displayName}.");
        }
    }
}
