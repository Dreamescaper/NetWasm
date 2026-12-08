// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Runtime.CompilerServices;

namespace MinimalApiApp;

// The closed generic types ASP.NET Core dependency injection closes at run time for endpoint
// routing and logging. NetWasm specializes every instantiation and cannot mint a type at run
// time, so every closed type the container asks for is named here as a compile-time root.
// Each name is a string literal: the compiler folds Type.GetType only for a constant argument.
internal static class NetWasmTypeRoots
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Preserve()
    {
        AssemblyReferences.Touch();
        Root("IOptions<RouteOptions>", GetIOptionsRouteOptions);
        Root("IOptions<RouteHandlerOptions>", GetIOptionsRouteHandlerOptions);
        Root("IOptions<LoggerFactoryOptions>", GetIOptionsLoggerFactoryOptions);
        Root("IOptions<LoggerFilterOptions>", GetIOptionsLoggerFilterOptions);
        Root("IOptions<MetricsOptions>", GetIOptionsMetricsOptions);
        Root("IOptions<StartupValidatorOptions>", GetIOptionsStartupValidatorOptions);
        Root("UnnamedOptionsManager<RouteOptions>", GetUnnamedOptionsManagerRouteOptions);
        Root("UnnamedOptionsManager<RouteHandlerOptions>", GetUnnamedOptionsManagerRouteHandlerOptions);
        Root("UnnamedOptionsManager<LoggerFactoryOptions>", GetUnnamedOptionsManagerLoggerFactoryOptions);
        Root("UnnamedOptionsManager<LoggerFilterOptions>", GetUnnamedOptionsManagerLoggerFilterOptions);
        Root("UnnamedOptionsManager<MetricsOptions>", GetUnnamedOptionsManagerMetricsOptions);
        Root("UnnamedOptionsManager<StartupValidatorOptions>", GetUnnamedOptionsManagerStartupValidatorOptions);
        Root("OptionsFactory<RouteOptions>", GetOptionsFactoryRouteOptions);
        Root("OptionsFactory<RouteHandlerOptions>", GetOptionsFactoryRouteHandlerOptions);
        Root("OptionsFactory<LoggerFactoryOptions>", GetOptionsFactoryLoggerFactoryOptions);
        Root("OptionsFactory<LoggerFilterOptions>", GetOptionsFactoryLoggerFilterOptions);
        Root("OptionsFactory<MetricsOptions>", GetOptionsFactoryMetricsOptions);
        Root("OptionsFactory<StartupValidatorOptions>", GetOptionsFactoryStartupValidatorOptions);
        Root("OptionsMonitor<RouteOptions>", GetOptionsMonitorRouteOptions);
        Root("OptionsMonitor<RouteHandlerOptions>", GetOptionsMonitorRouteHandlerOptions);
        Root("OptionsMonitor<LoggerFactoryOptions>", GetOptionsMonitorLoggerFactoryOptions);
        Root("OptionsMonitor<LoggerFilterOptions>", GetOptionsMonitorLoggerFilterOptions);
        Root("OptionsMonitor<MetricsOptions>", GetOptionsMonitorMetricsOptions);
        Root("OptionsMonitor<StartupValidatorOptions>", GetOptionsMonitorStartupValidatorOptions);
        Root("OptionsCache<RouteOptions>", GetOptionsCacheRouteOptions);
        Root("OptionsCache<RouteHandlerOptions>", GetOptionsCacheRouteHandlerOptions);
        Root("OptionsCache<LoggerFactoryOptions>", GetOptionsCacheLoggerFactoryOptions);
        Root("OptionsCache<LoggerFilterOptions>", GetOptionsCacheLoggerFilterOptions);
        Root("OptionsCache<MetricsOptions>", GetOptionsCacheMetricsOptions);
        Root("OptionsCache<StartupValidatorOptions>", GetOptionsCacheStartupValidatorOptions);
        Root("Logger<DefaultLinkGenerator>", GetLoggerDefaultLinkGenerator);
        Root("Logger<DefaultLinkParser>", GetLoggerDefaultLinkParser);
        Root("Logger<EndpointMiddleware>", GetLoggerEndpointMiddleware);
        Root("Logger<EndpointRoutingMiddleware>", GetLoggerEndpointRoutingMiddleware);
        Root("Logger<DfaMatcher>", GetLoggerDfaMatcher);
        Root("Logger<TreeRouter>", GetLoggerTreeRouter);
    }

    private static Type? GetIOptionsRouteOptions() => Type.GetType("Microsoft.Extensions.Options.IOptions`1[[Microsoft.AspNetCore.Routing.RouteOptions, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Options");
    private static Type? GetIOptionsRouteHandlerOptions() => Type.GetType("Microsoft.Extensions.Options.IOptions`1[[Microsoft.AspNetCore.Routing.RouteHandlerOptions, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Options");
    private static Type? GetIOptionsLoggerFactoryOptions() => Type.GetType("Microsoft.Extensions.Options.IOptions`1[[Microsoft.Extensions.Logging.LoggerFactoryOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options");
    private static Type? GetIOptionsLoggerFilterOptions() => Type.GetType("Microsoft.Extensions.Options.IOptions`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options");
    private static Type? GetIOptionsMetricsOptions() => Type.GetType("Microsoft.Extensions.Options.IOptions`1[[Microsoft.Extensions.Diagnostics.Metrics.MetricsOptions, Microsoft.Extensions.Diagnostics.Abstractions]], Microsoft.Extensions.Options");
    private static Type? GetIOptionsStartupValidatorOptions() => Type.GetType("Microsoft.Extensions.Options.IOptions`1[[Microsoft.Extensions.Options.StartupValidatorOptions, Microsoft.Extensions.Options]], Microsoft.Extensions.Options");
    private static Type? GetUnnamedOptionsManagerRouteOptions() => Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.AspNetCore.Routing.RouteOptions, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Options");
    private static Type? GetUnnamedOptionsManagerRouteHandlerOptions() => Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.AspNetCore.Routing.RouteHandlerOptions, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Options");
    private static Type? GetUnnamedOptionsManagerLoggerFactoryOptions() => Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.Extensions.Logging.LoggerFactoryOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options");
    private static Type? GetUnnamedOptionsManagerLoggerFilterOptions() => Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options");
    private static Type? GetUnnamedOptionsManagerMetricsOptions() => Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.Extensions.Diagnostics.Metrics.MetricsOptions, Microsoft.Extensions.Diagnostics.Abstractions]], Microsoft.Extensions.Options");
    private static Type? GetUnnamedOptionsManagerStartupValidatorOptions() => Type.GetType("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[Microsoft.Extensions.Options.StartupValidatorOptions, Microsoft.Extensions.Options]], Microsoft.Extensions.Options");
    private static Type? GetOptionsFactoryRouteOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.AspNetCore.Routing.RouteOptions, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Options");
    private static Type? GetOptionsFactoryRouteHandlerOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.AspNetCore.Routing.RouteHandlerOptions, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Options");
    private static Type? GetOptionsFactoryLoggerFactoryOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.Extensions.Logging.LoggerFactoryOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options");
    private static Type? GetOptionsFactoryLoggerFilterOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options");
    private static Type? GetOptionsFactoryMetricsOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.Extensions.Diagnostics.Metrics.MetricsOptions, Microsoft.Extensions.Diagnostics.Abstractions]], Microsoft.Extensions.Options");
    private static Type? GetOptionsFactoryStartupValidatorOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsFactory`1[[Microsoft.Extensions.Options.StartupValidatorOptions, Microsoft.Extensions.Options]], Microsoft.Extensions.Options");
    private static Type? GetOptionsMonitorRouteOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsMonitor`1[[Microsoft.AspNetCore.Routing.RouteOptions, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Options");
    private static Type? GetOptionsMonitorRouteHandlerOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsMonitor`1[[Microsoft.AspNetCore.Routing.RouteHandlerOptions, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Options");
    private static Type? GetOptionsMonitorLoggerFactoryOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsMonitor`1[[Microsoft.Extensions.Logging.LoggerFactoryOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options");
    private static Type? GetOptionsMonitorLoggerFilterOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsMonitor`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options");
    private static Type? GetOptionsMonitorMetricsOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsMonitor`1[[Microsoft.Extensions.Diagnostics.Metrics.MetricsOptions, Microsoft.Extensions.Diagnostics.Abstractions]], Microsoft.Extensions.Options");
    private static Type? GetOptionsMonitorStartupValidatorOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsMonitor`1[[Microsoft.Extensions.Options.StartupValidatorOptions, Microsoft.Extensions.Options]], Microsoft.Extensions.Options");
    private static Type? GetOptionsCacheRouteOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsCache`1[[Microsoft.AspNetCore.Routing.RouteOptions, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Options");
    private static Type? GetOptionsCacheRouteHandlerOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsCache`1[[Microsoft.AspNetCore.Routing.RouteHandlerOptions, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Options");
    private static Type? GetOptionsCacheLoggerFactoryOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsCache`1[[Microsoft.Extensions.Logging.LoggerFactoryOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options");
    private static Type? GetOptionsCacheLoggerFilterOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsCache`1[[Microsoft.Extensions.Logging.LoggerFilterOptions, Microsoft.Extensions.Logging]], Microsoft.Extensions.Options");
    private static Type? GetOptionsCacheMetricsOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsCache`1[[Microsoft.Extensions.Diagnostics.Metrics.MetricsOptions, Microsoft.Extensions.Diagnostics.Abstractions]], Microsoft.Extensions.Options");
    private static Type? GetOptionsCacheStartupValidatorOptions() => Type.GetType("Microsoft.Extensions.Options.OptionsCache`1[[Microsoft.Extensions.Options.StartupValidatorOptions, Microsoft.Extensions.Options]], Microsoft.Extensions.Options");
    private static Type? GetLoggerDefaultLinkGenerator() => Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Routing.DefaultLinkGenerator, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Logging.Abstractions");
    private static Type? GetLoggerDefaultLinkParser() => Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Routing.DefaultLinkParser, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Logging.Abstractions");
    private static Type? GetLoggerEndpointMiddleware() => Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Routing.EndpointMiddleware, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Logging.Abstractions");
    private static Type? GetLoggerEndpointRoutingMiddleware() => Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Routing.EndpointRoutingMiddleware, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Logging.Abstractions");
    private static Type? GetLoggerDfaMatcher() => Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Routing.Matching.DfaMatcher, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Logging.Abstractions");
    private static Type? GetLoggerTreeRouter() => Type.GetType("Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Routing.Tree.TreeRouter, Microsoft.AspNetCore.Routing]], Microsoft.Extensions.Logging.Abstractions");

    private static void Root(string displayName, Func<Type?> get)
    {
        try
        {
            if (get() is null)
            {
                throw new InvalidOperationException("The program did not keep " + displayName + ".");
            }
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("The ASP.NET Core type root " + displayName + " failed: " + exception.Message, exception);
        }
    }
}
