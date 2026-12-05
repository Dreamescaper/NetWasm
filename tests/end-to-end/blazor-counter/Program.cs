// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging.Abstractions;
using NetWasm.BlazorCounter;

using var renderer = new CounterRenderer();
await renderer.Dispatcher.InvokeAsync(async () =>
{
    var root = renderer.Attach(new Counter());
    await renderer.Render(root);
    var child = renderer.Child ?? throw new InvalidOperationException("The renderer did not instantiate the child.");
    VerifyCount(0);

    for (var count = 1; count <= 2; count++)
    {
        await renderer.DispatchEventAsync(renderer.ClickHandler, null, new MouseEventArgs());
        VerifyCount(count);
    }

    void VerifyCount(int expected)
    {
        if (renderer.Child != child || child.Count != expected || renderer.RenderedCount != expected.ToString())
        {
            throw new InvalidOperationException($"Expected the same child to receive and render count {expected}.");
        }
    }
});

sealed class CounterRenderer() : Renderer(new EmptyServices(), NullLoggerFactory.Instance, new CounterComponentActivator())
{
    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
    public ulong ClickHandler { get; private set; }
    public CountDisplay? Child { get; private set; }
    public string? RenderedCount { get; private set; }

    public int Attach(IComponent component) => AssignRootComponentId(component);
    public Task Render(int id) => RenderRootComponentAsync(id);

    protected override void HandleException(Exception exception) => throw exception;

    protected override Task UpdateDisplayAsync(in RenderBatch batch)
    {
        foreach (var frame in batch.ReferenceFrames.Array.AsSpan(0, batch.ReferenceFrames.Count))
        {
            if (frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "onclick")
            {
                ClickHandler = frame.AttributeEventHandlerId;
            }
            else if (frame.FrameType == RenderTreeFrameType.Component && frame.Component is CountDisplay child)
            {
                Child = child;
            }
            else if (frame.FrameType == RenderTreeFrameType.Text)
            {
                RenderedCount = frame.TextContent;
            }
        }
        return Task.CompletedTask;
    }

    private sealed class EmptyServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class CounterComponentActivator : IComponentActivator
    {
        public IComponent CreateInstance(Type componentType)
        {
            if (componentType == typeof(CountDisplay))
            {
                return new CountDisplay();
            }

            throw new InvalidOperationException("The counter renderer has no factory for this component.");
        }
    }
}
