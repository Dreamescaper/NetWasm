// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection.Metadata;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Core.IntermediateRepresentation.Attributes;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Attributes;

// Facade: what the run-time member tables (RuntimeTypeMemberTableReducer) build for a kept member: the construction of a
// property's, method's or parameter's own custom attributes, and a method's parameter metadata. Each attribute is planned
// as a type's attribute query plans it, and built by the same CIL builder, so its constructor and named arguments run
// as they do there.
internal sealed class MemberAttributeConstructions(
    MemberAttributeDescriptorReader attributes,
    IAttributeConstructionPlanner planner,
    IAttributeConstructionCilBuilder builder,
    MethodInstanceModel? parameterRecordConstructor,
    ImmutableDictionary<ConstantTypeCode, CliTypeIdentity> constantTypes)
{
    private readonly ConcurrentDictionary<(string Member, int Position), ImmutableArray<AttributeConstructionPlan>?> _plans = new();

    // CoreLib's RuntimeParameterRecord(string name, int attributes, bool hasDefault, object defaultValue), or null when
    // the program's CoreLib has none.
    public MethodInstanceModel? ParameterRecordConstructor { get; } = parameterRecordConstructor;

    // The boxed type of a parameter's constant default.
    public CliTypeIdentity? ConstantType(ConstantTypeCode code) => constantTypes.GetValueOrDefault(code);

    // The plans of the member's attributes in metadata order, or null when one of them cannot be built here: its
    // queries then throw PlatformNotSupportedException when they run.
    public ImmutableArray<AttributeConstructionPlan>? Plan(PropertyInstanceModel property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return Planned(property.CanonicalName, -2, () => attributes.Read(property));
    }

    public ImmutableArray<AttributeConstructionPlan>? Plan(MethodInstanceModel method)
    {
        ArgumentNullException.ThrowIfNull(method);
        return Planned(method.CanonicalName, -1, () => attributes.Read(method));
    }

    public ImmutableArray<AttributeConstructionPlan>? Plan(MethodInstanceModel method, int position)
    {
        ArgumentNullException.ThrowIfNull(method);
        return Planned(method.CanonicalName, position, () => attributes.ReadParameter(method, position));
    }

    public ImmutableArray<ParameterMetadata> Parameters(MethodInstanceModel method) =>
        attributes.ReadParameters(method.Definition, method.Signature.ParameterSignatureTypes.Length);

    // Leaves one constructed attribute on the stack; offsets are relative to the fragment.
    public AttributeCilFragment Build(AttributeConstructionPlan attribute, int firstLocal) =>
        builder.Build(attribute, firstLocal);

    private ImmutableArray<AttributeConstructionPlan>? Planned(string member, int position,
        Func<ImmutableArray<CustomAttributeDescriptor>> read) =>
        _plans.GetOrAdd((member, position), _ =>
        {
            try
            {
                return [.. read().Select(planner.Plan)];
            }
            catch (CompilerException)
            {
                return null;
            }
        });
}
