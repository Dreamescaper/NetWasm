// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Core.IntermediateRepresentation.Attributes;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Attributes;

// Facade: the construction of a kept property's own custom attributes, for the table Type.GetProperties' results
// answer attribute queries from (RuntimeTypeMemberTableReducer). Each attribute is planned as a type's attribute query
// plans it, and built by the same CIL builder, so its constructor and named arguments run as they do there.
internal sealed class PropertyAttributeConstructions(
    PropertyAttributeDescriptorReader attributes,
    IAttributeConstructionPlanner planner,
    IAttributeConstructionCilBuilder builder)
{
    private readonly ConcurrentDictionary<string, ImmutableArray<AttributeConstructionPlan>?> _plans = new(StringComparer.Ordinal);

    // The plans of the property's attributes in metadata order, or null when one of them cannot be built here: its
    // queries then throw PlatformNotSupportedException when they run.
    public ImmutableArray<AttributeConstructionPlan>? Plan(PropertyInstanceModel property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return _plans.GetOrAdd(property.CanonicalName, _ =>
        {
            try
            {
                return [.. attributes.Read(property).Select(planner.Plan)];
            }
            catch (CompilerException)
            {
                return null;
            }
        });
    }

    // Leaves one constructed attribute on the stack; offsets are relative to the fragment.
    public AttributeCilFragment Build(AttributeConstructionPlan attribute, int firstLocal) =>
        builder.Build(attribute, firstLocal);
}
