// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Core.IntermediateRepresentation.Attributes;

namespace NetWasm.Compiler.Analysis.Attributes;

// A switch over the program's assemblies answers an attribute query whose target is an Assembly known only at run time.
internal interface IRuntimeAssemblyAttributeCandidateSelector
{
    RuntimeAssemblyAttributeSelection Select(ResolvedAttributeQuery query, IEnumerable<CliTypeIdentity> runtimeTypes);
}

// One assembly of the program whose attributes answer the query, the type the switch compares the target's assembly
// with (its Type object names the assembly), and the selection planned for it.
internal sealed record RuntimeAssemblyAttributeCase(AssemblyIdentity Assembly, CliTypeIdentity Marker,
    AttributeQueryEntry Selection);

internal sealed record RuntimeAssemblyAttributeSelection(ImmutableArray<RuntimeAssemblyAttributeCase> Cases,
    string? Failure)
{
    public static RuntimeAssemblyAttributeSelection Unplannable(string failure) => new([], failure);
}

// Strategy: the assemblies the program can observe are those with a run-time type; each case is planned as the
// compile-time lowering plans a named assembly's query, and only those carrying an attribute of the filter become
// cases. The plans are kept, as the reducing closure asks again after every round.
internal sealed class RuntimeAssemblyAttributeCandidateSelector(IAttributeQueryPlanner planner) :
    IRuntimeAssemblyAttributeCandidateSelector
{
    private readonly IAttributeQueryPlanner _planner = planner ?? throw new ArgumentNullException(nameof(planner));
    private readonly ConcurrentDictionary<(AssemblyIdentity Assembly, CliTypeIdentity Filter,
        AttributeQueryOperation Operation, bool? Inherit), (AttributeQueryEntry? Entry, string? Failure)> _plans = new();

    public RuntimeAssemblyAttributeSelection Select(ResolvedAttributeQuery query, IEnumerable<CliTypeIdentity> runtimeTypes)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(runtimeTypes);
        if (query.Target is not null || query.TargetAssembly is not null || query.TargetModule is not null)
        {
            throw new ArgumentException("A run-time Assembly query has no compile-time target.", nameof(query));
        }
        var candidates = runtimeTypes
            .Where(type => type.Assembly is not null)
            .GroupBy(type => type.Assembly!.Value)
            .Select(group => (Assembly: group.Key,
                Marker: group.OrderBy(type => type.CanonicalName, StringComparer.Ordinal).First()))
            .OrderBy(candidate => candidate.Assembly.Name, StringComparer.Ordinal);
        var cases = ImmutableArray.CreateBuilder<RuntimeAssemblyAttributeCase>();
        foreach (var (assembly, marker) in candidates)
        {
            var key = (assembly, query.Filter, query.Call.Operation, query.InheritConstant);
            if (!_plans.TryGetValue(key, out var plan))
            {
                try
                {
                    plan = (_planner.Plan(query with { TargetAssembly = assembly }), null);
                }
                catch (CompilerException exception)
                {
                    // An assembly whose attribute cannot be built here: the query keeps its run-time implementation,
                    // and the build says why (NW1019).
                    plan = (null, exception.Diagnostic.Message);
                }
                _plans[key] = plan;
            }
            if (plan.Failure is { } failure)
            {
                return RuntimeAssemblyAttributeSelection.Unplannable(failure);
            }
            if (plan.Entry is { } selection && Answers(selection, query.InheritConstant))
            {
                cases.Add(new(assembly, marker, selection));
            }
        }
        return new(cases.ToImmutable(), null);
    }

    private static bool Answers(AttributeQueryEntry selection, bool? inherit) => inherit switch
    {
        true => Found(selection.Inherited),
        false => Found(selection.Direct),
        null => Found(selection.Direct) || Found(selection.Inherited),
    };

    private static bool Found(AttributeQueryResult result) => result is AttributeExistenceResult presence
        ? presence.IsDefined
        : !((AttributeRetrievalResult)result).Attributes.IsEmpty;
}
