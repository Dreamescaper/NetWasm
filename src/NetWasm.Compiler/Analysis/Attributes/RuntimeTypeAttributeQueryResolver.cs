// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Immutable;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Analysis.Attributes;

// Adapter: a target proven only to be a Type resolves as a closed type would. The compile-time resolver checks the
// filter and the inheritance choice with a stand-in target (any closed type), and the query keeps no target.
// A filter of object or Attribute (or none), or an interface, takes every attribute of every candidate type the program
// has, which would root each one's construction: those queries keep their run-time implementation.
internal sealed class RuntimeTypeAttributeQueryResolver(IAttributeQueryResolver resolver, CliTypeIdentity closedStandIn,
    ITypeDefinitionResolver? definitions = null, CliTypeIdentity? objectType = null, CliTypeIdentity? attributeType = null,
    CliTypeIdentity? assemblyType = null) :
    IRuntimeTypeAttributeQueryResolver
{
    private readonly IAttributeQueryResolver _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    private readonly CliTypeIdentity _standIn = closedStandIn ?? throw new ArgumentNullException(nameof(closedStandIn));

    private bool TakesEverything(CliTypeIdentity filter) =>
        filter.Equals(objectType) || filter.Equals(attributeType) ||
        definitions is not null && filter.Shape is CliTypeShape.Named or CliTypeShape.GenericInstantiation &&
        definitions.ResolveTypeIdentity(filter).IsInterface;

    public ResolvedAttributeQuery? ResolveRuntimeAssembly(AttributeQueryCall call,
        ImmutableArray<AttributeValueProof> stack)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (stack.IsDefault || stack.Length < call.ArgumentCount)
        {
            throw new ArgumentException("Query arguments must have validated stack entries.", nameof(stack));
        }
        if (assemblyType is null || call.TargetType is null || !call.TargetType.Equals(assemblyType))
        {
            return null;
        }
        var start = stack.Length - call.ArgumentCount;
        // A target the compile names (a Type, an assembly, a module) is answered at compile time, not here. An
        // Assembly-typed value without an identity is one known only at run time, as a Type parameter is.
        if (stack[start] is { Kind: AttributeValueKind.Assembly, Assembly: not null } or
            { Kind: AttributeValueKind.Module } or { Kind: AttributeValueKind.Type } or
            { Kind: AttributeValueKind.RuntimeType })
        {
            return null;
        }
        var standIn = closedStandIn.Assembly ?? attributeType?.Assembly;
        if (standIn is not { } standInAssembly)
        {
            return null;
        }
        // The compile-time resolver checks the filter and the inheritance choice with a stand-in assembly it knows;
        // the query keeps no assembly, and the switch answers each of the program's assemblies it names.
        return _resolver.Resolve(call,
                stack.SetItem(start, new AttributeValueProof(AttributeValueKind.Assembly, Assembly: standInAssembly))) is { } query
            ? query with { TargetAssembly = null, RuntimeAssemblyTarget = true }
            : null;
    }

    public ResolvedAttributeQuery? ResolveRuntimeType(AttributeQueryCall call, ImmutableArray<AttributeValueProof> stack)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (stack.IsDefault || stack.Length < call.ArgumentCount)
        {
            throw new ArgumentException("Query arguments must have validated stack entries.", nameof(stack));
        }
        var start = stack.Length - call.ArgumentCount;
        if (stack[start].Kind != AttributeValueKind.RuntimeType)
        {
            return null;
        }
        return _resolver.Resolve(call, stack.SetItem(start, new(AttributeValueKind.Type, _standIn))) is { } query &&
            !TakesEverything(query.Filter)
            ? query with { Target = null }
            : null;
    }
}
