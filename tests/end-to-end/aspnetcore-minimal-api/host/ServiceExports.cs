// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace MinimalApiHost;

// The wasi:http service bridge asks this Handle for each request. The ASP.NET Core app is a
// separate net11.0 assembly, compiled by the .NET SDK and then by NetWasm alongside this host.
public static partial class ServiceExports
{
    public static partial Task<HttpResponseMessage> Handle(HttpRequestMessage request) => Invoker.Handle(null, request);
}

internal static class Invoker
{
    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "Handle")]
    internal static extern Task<HttpResponseMessage> Handle(
        [UnsafeAccessorType("MinimalApiApp.WasmHosting, MinimalApiApp")] object? type,
        HttpRequestMessage request);
}
