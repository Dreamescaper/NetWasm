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
    IOpenGenericImplementationRoots openGenericImplementations,
    IErasedTypeRoots erasedTypes,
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
    private readonly IOpenGenericImplementationRoots _openGenericImplementations = openGenericImplementations ??
        throw new ArgumentNullException(nameof(openGenericImplementations));
    private readonly IErasedTypeRoots _erasedTypes = erasedTypes ??
        throw new ArgumentNullException(nameof(erasedTypes));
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
        // Service targets are the types a container is actually asked for: the program's GetRequiredService<T> and
        // registration calls, plus every reflected type's constructor parameters (DI resolves them as services). Not
        // every constructed generic type: List<T> is not the service an IList<T> parameter asks for just because the
        // program has both.
        var serviceRequests = session.State.ServiceRequests.ToArray();
        var reflectedTypes = session.State.RuntimeTypes
            // A registration's implementation type is often only a generic method's type argument
            // (ServiceDescriptor.Singleton<ILoggerFactory, LoggerFactory>()).
            .Concat(session.State.MethodInstances.Values.SelectMany(method => method.MethodArguments))
            .ToArray();
        foreach (var (type, constructors) in _openGenericImplementations.Read(
            serviceRequests, reflectedTypes, session.State.OpenRegistrations, session))
        {
            session.AddRuntimeType(type);
            // A closed instantiation is not one of the definition's EntityKeys, so its type facts and table entry
            // come from the constructed set as well.
            session.AddConstructedType(type);
            foreach (var constructor in constructors)
            {
                session.AddMethodDescriptor(constructor);
            }
        }
        foreach (var (type, constructors) in _erasedTypes.Read())
        {
            session.AddRuntimeType(type);
            // A closed instantiation is not one of the definition's EntityKeys, so its type facts and table entry
            // come from the constructed set as well.
            session.AddConstructedType(type);
            foreach (var constructor in constructors)
            {
                session.AddMethodDescriptor(constructor);
            }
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
        foreach (var (type, constructors) in _routeTypes.Read())
        {
            session.AddRuntimeType(type);
            session.AddConstructedType(type);
            foreach (var constructor in constructors)
            {
                session.AddMethodDescriptor(constructor);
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
