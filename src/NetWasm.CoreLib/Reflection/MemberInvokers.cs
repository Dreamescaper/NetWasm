// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

namespace System.Reflection;

// .NET 8's invokers over a constructor or method the program keeps and executes through member invocation
// (RuntimeTypeMembers.Invoke). As on .NET, the member's own exception is not wrapped.
public sealed class ConstructorInvoker
{
    private readonly ConstructorInfo _constructor;

    private ConstructorInvoker(ConstructorInfo constructor) => _constructor = constructor;

    public static ConstructorInvoker Create(ConstructorInfo constructor)
    {
        ArgumentNullException.ThrowIfNull(constructor);
        return constructor is RuntimeConstructorInfo
            ? new ConstructorInvoker(constructor)
            : throw new ArgumentException("The constructor must be a runtime constructor.", nameof(constructor));
    }

    public object Invoke() => Run([]);
    public object Invoke(object? arg1) => Run([arg1]);
    public object Invoke(object? arg1, object? arg2) => Run([arg1, arg2]);
    public object Invoke(object? arg1, object? arg2, object? arg3) => Run([arg1, arg2, arg3]);
    public object Invoke(object? arg1, object? arg2, object? arg3, object? arg4) => Run([arg1, arg2, arg3, arg4]);
    public object Invoke(Span<object?> arguments) => Run(arguments.ToArray());

    private object Run(object?[] arguments) =>
        RuntimeTypeMembers.Invoke(_constructor, null, arguments, BindingFlags.DoNotWrapExceptions, null)!;
}

public sealed class MethodInvoker
{
    private readonly MethodBase _method;

    private MethodInvoker(MethodBase method) => _method = method;

    public static MethodInvoker Create(MethodBase method)
    {
        ArgumentNullException.ThrowIfNull(method);
        return method is RuntimeMethodInfo or RuntimeConstructorInfo
            ? new MethodInvoker(method)
            : throw new ArgumentException("The method must be a runtime method.", nameof(method));
    }

    public object? Invoke(object? obj) => Run(obj, []);
    public object? Invoke(object? obj, object? arg1) => Run(obj, [arg1]);
    public object? Invoke(object? obj, object? arg1, object? arg2) => Run(obj, [arg1, arg2]);
    public object? Invoke(object? obj, object? arg1, object? arg2, object? arg3) => Run(obj, [arg1, arg2, arg3]);
    public object? Invoke(object? obj, object? arg1, object? arg2, object? arg3, object? arg4) =>
        Run(obj, [arg1, arg2, arg3, arg4]);
    public object? Invoke(object? obj, Span<object?> arguments) => Run(obj, arguments.ToArray());

    private object? Run(object? obj, object?[] arguments) =>
        RuntimeTypeMembers.Invoke(_method, obj, arguments, BindingFlags.DoNotWrapExceptions, null);
}
