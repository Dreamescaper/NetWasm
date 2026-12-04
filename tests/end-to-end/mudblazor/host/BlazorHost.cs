// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;

namespace MudSample.NetWasm;

// Blazor's runtime.runMain: the template's top-level Program, which is internal to MudSample.
public static partial class BlazorHost
{
    [JSExport]
    public static Task RunMain() => Main(null, []);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "<Main>$")]
    private static extern Task Main([UnsafeAccessorType("Program, MudSample")] object? program, string[] args);
}
