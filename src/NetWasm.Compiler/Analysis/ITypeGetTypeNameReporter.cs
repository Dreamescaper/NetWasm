// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Extensions.Logging;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Analysis;

// Warns once for each Type.GetType constant name the compiler could not resolve. The call keeps the run-time path,
// which returns null or throws TypeLoadException as throwOnError says; the build does not fail.
internal interface ITypeGetTypeNameReporter
{
    void Unresolved(MethodDefinitionModel method, int ilOffset, string name);
}

internal sealed class NoTypeGetTypeNameReporter : ITypeGetTypeNameReporter
{
    public static NoTypeGetTypeNameReporter Instance { get; } = new();

    public void Unresolved(MethodDefinitionModel method, int ilOffset, string name)
    {
    }
}

internal sealed class TypeGetTypeNameReporter(ILogger<TypeGetTypeNameReporter> logger) : ITypeGetTypeNameReporter
{
    private static readonly System.Action<ILogger, string, string, System.Exception?> LogUnresolved =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            new EventId((int)DiagnosticCode.UnresolvedTypeName, "NW1020"),
            "{Method} calls Type.GetType with \"{Name}\", which the compiler could not resolve; the call keeps its " +
            "run-time lookup and returns null or throws TypeLoadException. Name the type in code or pass an " +
            "assembly-qualified, resolvable name.");

    private readonly ConcurrentDictionary<(string Method, string Name), byte> _reported = new();

    public void Unresolved(MethodDefinitionModel method, int ilOffset, string name)
    {
        var display = method.Key + "::" + method.Name + " IL_" + ilOffset.ToString("x4", CultureInfo.InvariantCulture);
        if (!_reported.TryAdd((display, name), 0) || !logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }
        LogUnresolved(logger, display, name, null);
    }
}
