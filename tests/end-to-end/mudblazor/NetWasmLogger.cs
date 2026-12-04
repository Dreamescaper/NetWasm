// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using Microsoft.Extensions.Logging;

namespace NetWasm.Logging;

// The non-generic logger NetWasm's compiler erases Microsoft.Extensions.Logging.Logger`1 to. A closed-world program
// cannot create Logger<T> for every service a container asks for, so it compiles this one type instead: every member
// forwards to a single category's logger, as Logger<T>'s did, and any ILogger satisfies ILogger<T>.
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
