// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;

namespace BlazorSample.NetWasm;

// Blazor's runtime.runMain: the template's top-level Program, which is internal to BlazorSample.
public static partial class BlazorHost
{
    [JSExport]
    public static Task RunMain()
    {
        // A missing Type.GetType root is a fixture error; report it before the export boundary reduces it to a type id.
        try
        {
            PreserveTypes(null);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("NetWasm type roots exception:");
            Console.Error.WriteLine(exception.ToString());
            throw;
        }
        return Main(null, []);
    }

    // The fixture's Type.GetType roots, which the closed-world compiler needs for the DI types Blazor resolves by
    // name. The type is public but in the sample assembly, so reach it the same way as Program.
    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "Preserve")]
    private static extern void PreserveTypes(
        [UnsafeAccessorType("NetWasm.Logging.NetWasmTypeRoots, BlazorSample")] object? type);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "<Main>$")]
    private static extern Task Main([UnsafeAccessorType("Program, BlazorSample")] object? program, string[] args);
}
