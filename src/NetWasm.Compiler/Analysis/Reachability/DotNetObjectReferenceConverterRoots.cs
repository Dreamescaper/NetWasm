// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

internal interface IDotNetObjectReferenceConverterRoots
{
    IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Members)> Read(
        ReachabilitySession session);
}

// Microsoft.JSInterop's converter factory closes DotNetObjectReferenceJsonConverter<T> with
// typeof(DotNetObjectReferenceJsonConverter<>).MakeGenericType(T) when a DotNetObjectReference<T> value reaches JSON.
// The closed converter is only named at run time, so the factory's own generic method does not keep it: keep the closed
// converter of every DotNetObjectReference<T> the program allocates or names, with its constructor and members.
internal sealed class DotNetObjectReferenceConverterRoots(
    ITypeFinder types,
    ITypeIdentityResolver identities,
    DynamicallyAccessedMemberRoots accessedMembers) : IDotNetObjectReferenceConverterRoots
{
    private const string ReferenceName = "Microsoft.JSInterop.DotNetObjectReference`1";
    private const string ConverterName =
        "Microsoft.JSInterop.Infrastructure.DotNetObjectReferenceJsonConverter`1";

    private CliTypeIdentity? _reference;
    private CliTypeIdentity? _converter;
    private bool _resolved;

    public IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Members)> Read(
        ReachabilitySession session)
    {
        if (!Resolve())
        {
            yield break;
        }
        var seen = new HashSet<CliTypeIdentity>();
        foreach (var type in session.State.AllocatedTypes
                     .Concat(session.State.ConstructedTypes)
                     .Concat(session.State.RuntimeTypes)
                     .ToArray())
        {
            if (type.Shape != CliTypeShape.GenericInstantiation ||
                type.TypeArguments.Length != 1 ||
                type.ElementType?.Equals(_reference!) != true ||
                !seen.Add(type))
            {
                continue;
            }
            var converter = CliTypeIdentity.GenericInstantiation(_converter!, type.TypeArguments);
            var members = accessedMembers.Read(DynamicallyAccessedMemberTypes.All, converter);
            if (!members.IsEmpty)
            {
                yield return (converter, members);
            }
        }
    }

    private bool Resolve()
    {
        if (_resolved)
        {
            return _reference is not null && _converter is not null;
        }
        _resolved = true;
        try
        {
            _reference = identities.GetTypeIdentity(types.FindType(ReferenceName).Key);
            _converter = identities.GetTypeIdentity(types.FindType(ConverterName).Key);
        }
        catch (CompilerException)
        {
            // A program without Microsoft.JSInterop has no such companion type.
        }
        return _reference is not null && _converter is not null;
    }
}
