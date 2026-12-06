// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.JSInterop;
using Microsoft.Extensions.Logging;
using System.Runtime.CompilerServices;
using System.Collections.Generic;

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
