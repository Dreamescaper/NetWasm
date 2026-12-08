// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Reflection;

namespace System.Runtime.CompilerServices
{
    // A delegate type's Invoke method for a type known when compiling. The compiler replaces
    // InvokeMethodHandle<TDelegate> with that Invoke's method token, so only the delegate types code
    // names carry Invoke metadata; a delegate known only at run time has none.
    internal static class DelegateMetadata
    {
        internal static MethodInfo GetInvokeMethod<TDelegate>() =>
            (MethodInfo)MethodBase.GetMethodFromHandle(
                InvokeMethodHandle<TDelegate>(),
                typeof(TDelegate).TypeHandle)!;

        // Delegate.DynamicInvoke on a delegate whose type the call site names; the compiler calls
        // this in its place.
        internal static object? DynamicInvoke<TDelegate>(Delegate target, object?[]? args) =>
            RuntimeMemberExecution.InvokeDelegate(
                GetInvokeMethod<TDelegate>(),
                target ?? throw new NullReferenceException(),
                args);

        // Delegate.DynamicInvoke on a delegate whose type the program carries but the call site does not name: the
        // compiler compares the runtime type and passes that delegate type's Invoke, so one intrinsic call answers
        // every such type (the generic form above would instantiate per delegate type).
        internal static object? DynamicInvokeAny(MethodInfo invoke, Delegate target, object?[]? args) =>
            RuntimeMemberExecution.InvokeDelegate(
                invoke,
                target ?? throw new NullReferenceException(),
                args);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern RuntimeMethodHandle InvokeMethodHandle<TDelegate>();

        // Delegate.DynamicInvoke on a delegate whose type is known only at run time. The compiler writes this body
        // once per program: it compares the delegate's runtime type with the program's supported delegate types and
        // calls DynamicInvokeAny with the matching Invoke. Every DynamicInvoke call site calls this shared helper,
        // instead of carrying its own copy of the switch.
        internal static object? DynamicInvokeDynamic(Delegate target, object?[]? args) =>
            throw new InvalidOperationException(
                "The NetWasm compiler did not lower the dynamic delegate dispatcher.");

        // What InvokeMethodHandle becomes for a type argument that is not a concrete delegate type.
        internal static RuntimeMethodHandle ThrowNotDelegate() =>
            throw new ArgumentException("The type must be a concrete delegate type.");

        internal static PlatformNotSupportedException UnknownDelegateType() => new(
            "A delegate's Invoke metadata is available only for a delegate type known when compiling, " +
            "such as a variable of that delegate type; this delegate's type is known only at run time.");

        internal static PlatformNotSupportedException UnknownDelegateType(Type delegateType) => new(
            "A delegate's Invoke metadata is available only for a delegate type known when compiling, " +
            "such as a variable of that delegate type; this delegate's type is known only at run time. " +
            "The runtime delegate type was '" + delegateType + "'.");
    }
}
