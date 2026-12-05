// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using Microsoft.AspNetCore.Components.Web;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace NetWasm.BlazorCounter;

[SupportedOSPlatform("browser")]
public static partial class BrowserCounter
{
    private static CounterRenderer? renderer;

    [JSExport]
    public static string Mount()
    {
        renderer = new CounterRenderer();
        Complete(renderer.Dispatcher.InvokeAsync(() => renderer.Render(renderer.Attach(new Counter()))));
        return ReadRenderedCount(renderer);
    }

    [JSExport]
    public static string Click()
    {
        var active = renderer ?? throw new InvalidOperationException("Mount the counter first.");
        Complete(active.Dispatcher.InvokeAsync(() => active.DispatchEventAsync(active.ClickHandler, null, new MouseEventArgs())));
        return ReadRenderedCount(active);
    }

    private static string ReadRenderedCount(CounterRenderer active) =>
        active.RenderedCount ?? throw new InvalidOperationException("The child did not render its count.");

    private static void Complete(Task operation)
    {
        if (!operation.IsCompleted)
        {
            throw new InvalidOperationException("The counter's renderer yielded during a synchronous browser call.");
        }

        operation.GetAwaiter().GetResult();
    }
}
