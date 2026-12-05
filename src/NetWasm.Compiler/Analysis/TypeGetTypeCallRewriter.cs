// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Generic;
using System.Collections.Immutable;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis;

// Rewrites a Type.GetType call whose name resolved at compile time to the type token and materialization typeof uses.
// The argument pushes stay (their effects, if any, run); the call's arguments are popped and the resolved type is
// pushed. An unresolved constant keeps the call and its run-time path, and reports a warning.
internal sealed class TypeGetTypeCallRewriter(
    ICalledMethodResolver calledMethods,
    ITypeNameConstantResolver? names,
    ITypeGetTypeNameReporter reporter) : IMethodRewriteRule
{
    public CilMethodBody Rewrite(CilMethodBody body) => Rewrite(body, out _);

    // The same number of instructions, so offsets, branches and every later call-site fact stay where analysis put
    // them: the name push becomes the type token, the optional bool pushes become nops, and the call becomes the
    // materialization. The offsets of the calls rewritten this way are returned so their call-site facts can go.
    public CilMethodBody Rewrite(CilMethodBody body, out ImmutableArray<int> rewrittenCallOffsets)
    {
        rewrittenCallOffsets = [];
        if (names is null)
        {
            return body;
        }
        CilInstruction[]? instructions = null;
        var offsets = new List<int>();
        for (var index = 0; index < body.Instructions.Length; index++)
        {
            var call = body.Instructions[index];
            if (call.Operation != CilOperation.Call || calledMethods.Resolve(call) is not { } target ||
                !TypeGetTypeCall.IsTypeGetType(target))
            {
                continue;
            }
            var argumentCount = target.Signature.ParameterTypes.Length;
            if (!TypeGetTypeCall.TryGetConstantName(body.Instructions, index, argumentCount, out var name))
            {
                continue;
            }
            if (names.Resolve(name, body.Method.Key.Assembly) is not { } type)
            {
                reporter.Unresolved(body.Method, call.Offset, name);
                continue;
            }
            instructions ??= [.. body.Instructions];
            var nameIndex = index - argumentCount;
            instructions[nameIndex] = instructions[nameIndex] with
            {
                Operation = CilOperation.LoadTypeToken,
                Operand = new CilOperand.TypeIdentity(type),
            };
            for (var argument = nameIndex + 1; argument < index; argument++)
            {
                instructions[argument] = instructions[argument] with
                {
                    Operation = CilOperation.Nop,
                    Operand = new CilOperand.None(),
                };
            }
            instructions[index] = instructions[index] with
            {
                Operation = CilOperation.MaterializeType,
                Operand = new CilOperand.TypeIdentity(type),
            };
            offsets.Add(call.Offset);
        }
        if (instructions is null)
        {
            return body;
        }
        rewrittenCallOffsets = [.. offsets];
        return body with { Instructions = [.. instructions] };
    }
}
