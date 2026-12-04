// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: NetWasm-Community-1.0

using System;
using System.Collections.Immutable;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Analysis;

// A call of System.Type.GetType(string), (string, bool) or (string, bool, bool) whose name is an immediate ldstr. The
// compiler resolves the name so the call needs no run-time lookup; any other shape stays on the run-time path.
internal static class TypeGetTypeCall
{
    public static bool IsTypeGetType(MethodInstanceModel method) =>
        method.Definition.IsStatic &&
        method.Definition.Name == "GetType" &&
        method.DeclaringType.FullName == "System.Type";

    // The name is the first argument's push. Rooting only needs it; rewriting also needs the optional bool constants
    // to be immediate, so dropping their pushes cannot drop an effect.
    public static bool TryGetName(
        ImmutableArray<CilInstruction> instructions, int callIndex, int argumentCount, out string name)
    {
        name = "";
        if (argumentCount is < 1 or > 3 || callIndex < argumentCount)
        {
            return false;
        }
        var nameIndex = callIndex - argumentCount;
        if (instructions[nameIndex] is not { Operation: CilOperation.LoadString, Operand: CilOperand.UserString literal })
        {
            return false;
        }
        name = literal.Value;
        return true;
    }

    public static bool TryGetConstantName(
        ImmutableArray<CilInstruction> instructions, int callIndex, int argumentCount, out string name)
    {
        if (!TryGetName(instructions, callIndex, argumentCount, out name))
        {
            return false;
        }
        var nameIndex = callIndex - argumentCount;
        for (var index = nameIndex + 1; index < callIndex; index++)
        {
            if (instructions[index].Operation != CilOperation.LoadInt32)
            {
                return false;
            }
        }
        return true;
    }
}
