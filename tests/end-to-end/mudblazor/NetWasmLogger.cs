// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using Microsoft.Extensions.Logging;

namespace NetWasm.Logging;

public sealed class NetWasmLogger : ILogger
{
    private readonly ILogger _logger;

    public NetWasmLogger(ILoggerFactory factory) => _logger = factory.CreateLogger("NetWasm");

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => _logger.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => _logger.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        _logger.Log(logLevel, eventId, state, exception, formatter);
}

// The Blazor renderer names some types as assembly-qualified strings and closes an open generic from one of them.
// Each constant Type.GetType call is rewritten by the compiler into a type token and keeps that type alive; the
// checks prove the root worked. RunMain calls Preserve once before Blazor starts.
public static class NetWasmTypeRoots
{
    public static void Preserve()
    {
        if (Type.GetType("Microsoft.JSInterop.Infrastructure.DotNetObjectReferenceJsonConverter`1[" +
                "[Microsoft.AspNetCore.Components.RenderTree.WebRenderer+WebRendererInteropMethods, " +
                "Microsoft.AspNetCore.Components.Web]], Microsoft.JSInterop") is null)
        {
            throw new InvalidOperationException("The Blazor JSON converter type was not kept.");
        }
    }
}
