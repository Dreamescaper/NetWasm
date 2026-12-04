// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using Microsoft.Extensions.Logging;

namespace NetWasm.Logging;

public sealed class NetWasmLogger : ILogger
{
    private readonly ILogger _logger;

    public NetWasmLogger(ILoggerFactory factory)
    {
        // The Blazor renderer's JSON converter is named as an open generic and closed at run time; keep the closed
        // converter this app's interop names. The Type.GetType call is rewritten to the type token.
        if (Type.GetType("Microsoft.JSInterop.Infrastructure.DotNetObjectReferenceJsonConverter`1[" +
                "[Microsoft.AspNetCore.Components.RenderTree.WebRenderer+WebRendererInteropMethods, " +
                "Microsoft.AspNetCore.Components.Web]], Microsoft.JSInterop") is null)
        {
            throw new InvalidOperationException("The Blazor JSON converter type was not kept.");
        }
        _logger = factory.CreateLogger("NetWasm");
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => _logger.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => _logger.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        _logger.Log(logLevel, eventId, state, exception, formatter);
}
