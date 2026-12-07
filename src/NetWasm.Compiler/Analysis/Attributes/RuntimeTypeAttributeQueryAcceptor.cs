// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Analysis.Attributes;

// Strategy: the one decision on a query whose target is a Type known only at run time, which the reducer acts on and the
// final program's report explains, so the two never disagree.
internal sealed class RuntimeTypeAttributeQueryAcceptor(
    IRuntimeTypeAttributeQueryResolver resolver,
    IRuntimeTypeAttributeCandidateSelector candidates,
    IRuntimeAssemblyAttributeCandidateSelector assemblyCandidates) : IRuntimeTypeAttributeQueryAcceptor
{
    private readonly IRuntimeTypeAttributeQueryResolver _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    private readonly IRuntimeTypeAttributeCandidateSelector _candidates = candidates ??
        throw new ArgumentNullException(nameof(candidates));
    private readonly IRuntimeAssemblyAttributeCandidateSelector _assemblyCandidates = assemblyCandidates ??
        throw new ArgumentNullException(nameof(assemblyCandidates));

    public RuntimeTypeAttributeQueryDecision Decide(AttributeQueryCall call, ImmutableArray<AttributeValueProof> stack,
        IEnumerable<CliTypeIdentity> runtimeTypes)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(runtimeTypes);
        if (stack.IsDefault || stack.Length < call.ArgumentCount)
        {
            throw new ArgumentException("Query arguments must have validated stack entries.", nameof(stack));
        }
        if (_resolver.ResolveRuntimeAssembly(call, stack) is { } assemblyQuery)
        {
            var assemblySelection = _assemblyCandidates.Select(assemblyQuery, runtimeTypes);
            return assemblySelection.Failure is { } assemblyFailure
                ? new RuntimeTypeAttributeQueryDecision.Unbuildable(assemblyFailure)
                : new RuntimeTypeAttributeQueryDecision.AnsweredAssembly(assemblyQuery, assemblySelection.Cases);
        }
        if (stack[stack.Length - call.ArgumentCount].Kind != AttributeValueKind.RuntimeType)
        {
            return new RuntimeTypeAttributeQueryDecision.NotRunTimeType();
        }
        if (_resolver.ResolveRuntimeType(call, stack) is not { } query)
        {
            return new RuntimeTypeAttributeQueryDecision.Unresolved();
        }
        var selection = _candidates.Select(query, runtimeTypes);
        return selection.Failure is { } failure
            ? new RuntimeTypeAttributeQueryDecision.Unbuildable(failure)
            : new RuntimeTypeAttributeQueryDecision.Answered(query, selection.Cases);
    }
}
