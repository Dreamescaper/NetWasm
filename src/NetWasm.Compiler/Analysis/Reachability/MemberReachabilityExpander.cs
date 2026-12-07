// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using NetWasm.Compiler;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Core.Types;
using NetWasm.Compiler.Metadata;
using NetWasm.Compiler.Analysis.ManagedCallSites;
using NetWasm.Compiler.Analysis.Delegates;

namespace NetWasm.Compiler.Analysis.Reachability;

internal sealed class MemberReachabilityExpander(
    IMemberDescriptorPlanner memberDescriptors,
    IMemberExecutionPlanner memberExecutions,
    IDispatchTargetResolver dispatchTargets,
    IDispatchTargetBodyClassifier dispatchTargetBodies,
    IDynamicallyAccessedMemberRoots accessedMembers,
    ITypeValueFlow typeValues,
    ITypeNameRoots typeNameRoots,
    IDotNetObjectReferenceConverterRoots dotNetObjectReferenceConverters,
    IRouteTypeRoots routeTypes) : IMemberReachabilityExpander
{
    private readonly IMemberDescriptorPlanner _memberDescriptors = memberDescriptors ??
        throw new ArgumentNullException(nameof(memberDescriptors));
    private readonly IMemberExecutionPlanner _memberExecutions = memberExecutions ??
        throw new ArgumentNullException(nameof(memberExecutions));
    private readonly IDispatchTargetResolver _dispatchTargets = dispatchTargets ??
        throw new ArgumentNullException(nameof(dispatchTargets));
    private readonly IDispatchTargetBodyClassifier _dispatchTargetBodies = dispatchTargetBodies ??
        throw new ArgumentNullException(nameof(dispatchTargetBodies));
    private readonly ITypeValueFlow _typeValues = typeValues ??
        throw new ArgumentNullException(nameof(typeValues));
    private readonly IDynamicallyAccessedMemberRoots _accessedMembers = accessedMembers ??
        throw new ArgumentNullException(nameof(accessedMembers));
    private readonly ITypeNameRoots _typeNameRoots = typeNameRoots ??
        throw new ArgumentNullException(nameof(typeNameRoots));
    private readonly IDotNetObjectReferenceConverterRoots _dotNetObjectReferenceConverters =
        dotNetObjectReferenceConverters ?? throw new ArgumentNullException(nameof(dotNetObjectReferenceConverters));
    private readonly IRouteTypeRoots _routeTypes = routeTypes ??
        throw new ArgumentNullException(nameof(routeTypes));

    public void Expand(ReachabilitySession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        foreach (var method in session.State.MethodInstances.Values)
        {
            foreach (var accessor in _accessedMembers.Read(method))
            {
                session.AddMethodDescriptor(accessor);
            }
        }
        // A Type value that reached [DynamicallyAccessedMembers] keeps the members the flags name, as ILLink's
        // reflection dataflow does; those methods then follow their own dependencies on the next closure pass.
        foreach (var root in _typeValues.Read(session))
        {
            session.AddMethodDescriptor(root);
        }
        foreach (var (type, constructors) in _typeNameRoots.Read(session.State.TypeNameRoots))
        {
            session.AddRuntimeType(type);
            session.AddConstructedType(type);
            foreach (var constructor in constructors)
            {
                session.AddMethodDescriptor(constructor);
            }
        }
        foreach (var (type, members) in _dotNetObjectReferenceConverters.Read(session))
        {
            session.AddRuntimeType(type);
            session.AddConstructedType(type);
            foreach (var member in members)
            {
                session.AddMethodDescriptor(member);
            }
        }
        foreach (var (type, constructors, members) in _routeTypes.Read())
        {
            session.AddRuntimeType(type);
            session.AddConstructedType(type);
            foreach (var constructor in constructors)
            {
                session.AddMethodDescriptor(constructor);
            }
            // The renderer's property activator enumerates the page's properties by reflection (its annotations keep
            // them for statically named components); [Inject] properties and their accessors must be there.
            foreach (var member in members)
            {
                session.AddMethodDescriptor(member);
            }
        }
        var memberDescriptorPlan = _memberDescriptors.Build(
            new MemberDescriptorPlanningRequest(
                session.State.MethodDescriptors.ToImmutable(),
                session.State.FieldDescriptors.ToImmutable(),
                IncludePropertyAssociations: true,
                IncludeNames: session.State.RequiresMemberNames));
        foreach (var method in memberDescriptorPlan.Methods.Values)
        {
            session.AddMethodDescriptor(method);
        }
        foreach (var field in memberDescriptorPlan.Fields.Values)
        {
            session.AddFieldDescriptor(field);
        }
        foreach (var property in memberDescriptorPlan.Properties.Values)
        {
            session.AddPropertyDescriptor(property);
        }
        foreach (var type in memberDescriptorPlan.RequiredTypes)
        {
            session.AddDescriptorType(type);
        }
        session.State.NamedMemberDescriptors.UnionWith(
            memberDescriptorPlan.NamedDescriptors);
        session.State.Strings.UnionWith(memberDescriptorPlan.NameStrings);
        var memberExecution = _memberExecutions.Plan(
            session.State.MethodInstances.Values,
            session.State.MethodDescriptors.Values,
            session.State.FieldDescriptors.Values);
        if (memberExecution.UnsupportedTarget is not null)
        {
            session.EnqueueGenerated(memberExecution.UnsupportedTarget);
        }
        if (memberExecution.DelegateInvocation is { } delegateInvocation)
        {
            session.EnqueueGenerated(delegateInvocation.UnsupportedTarget);
            session.EnqueueGenerated(delegateInvocation.ArgumentTarget);
            session.EnqueueGenerated(delegateInvocation.ParameterCountTarget);
            session.EnqueueGenerated(delegateInvocation.InvocationTarget);
            foreach (var method in delegateInvocation.Methods.Values)
            {
                foreach (var parameter in method.Signature.ParameterSignatureTypes)
                {
                    session.AddMemberExecutionValue(
                        parameter.StackKind == CliValueKind.ManagedAddress
                            ? parameter.ElementType!
                            : parameter);
                }
                session.AddMemberExecutionValue(method.Signature.ReturnSignatureType);
            }
        }
        var plannedExecutions = memberExecution.Methods.ToBuilder();
        foreach (var pair in memberExecution.Methods)
        {
            var execution = pair.Value;
            MethodInstanceModel method = execution.Descriptor;
            if (method.Definition.Name == ".ctor")
            {
                // New runs the constructor on an object or box the intrinsic allocates.
                session.VisitGenerated(CilOperation.NewObject, method);
                session.AddAllocatedType(method.DeclaringType);
            }
            else if (!execution.RequiresDispatch)
            {
                session.VisitGenerated(CilOperation.Call, method);
            }
            else
            {
                var targets = session.State.AllocatedTypes
                    .OrderBy(type => type.CanonicalName, StringComparer.Ordinal)
                    .Select(type => _dispatchTargets.Resolve(method, type))
                    .Where(target => target is not null && _dispatchTargetBodies.RunsAsBody(target.Method))
                    .Select(target => target!)
                    .DistinctBy(target => (
                        target.ReceiverType.CanonicalName,
                        target.Method.CanonicalName))
                    .ToImmutableArray();
                foreach (var target in targets)
                {
                    session.VisitGenerated(CilOperation.CallVirtual, target.Method);
                }
                plannedExecutions[pair.Key] = execution with
                {
                    Targets = targets,
                };
            }
            foreach (var parameter in method.Signature.ParameterSignatureTypes)
            {
                session.AddMemberExecutionValue(parameter);
            }
            session.AddMemberExecutionValue(method.Signature.ReturnSignatureType);
            if (!method.Definition.IsStatic && method.DeclaringType.IsValueType)
            {
                // The receiver arrives boxed, and the intrinsic checks the box's type.
                session.AddMemberExecutionValue(method.DeclaringType);
            }
        }
        foreach (var field in memberExecution.Fields.Values)
        {
            session.VisitField(field);
            session.AddMemberExecutionValue(field.FieldType);
            if (!field.Definition.IsStatic && field.DeclaringType.IsValueType)
            {
                session.AddMemberExecutionValue(field.DeclaringType);
            }
        }
        session.State.MemberExecution = memberExecution with
        {
            Methods = plannedExecutions.ToImmutable(),
        };
    }
}
