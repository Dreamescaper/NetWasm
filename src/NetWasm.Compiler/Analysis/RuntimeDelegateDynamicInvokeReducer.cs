// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using NetWasm.Compiler.Analysis.Attributes;
using NetWasm.Compiler.Analysis.Constants;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Core.Types;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis;

// A call to Delegate.DynamicInvoke whose receiver the call site types as Delegate or MulticastDelegate keeps the
// call, whose delegate type is known only at run time (DelegateDynamicInvokeCallRewriter rewrites the ones a concrete
// delegate type names). This reduction answers it: the receiver's runtime type is compared with each supported
// delegate type of the program, and the match runs that type's Invoke through DelegateMetadata.DynamicInvokeAny,
// which converts the object[] arguments, checks their count and wraps what the target throws. The Invoke method
// passes as the type's method token, so all cases share one intrinsic call (a DynamicInvoke<TDelegate> per type would
// instantiate the intrinsic's whole dispatch for every delegate type of the program, quadratic in its size). A
// delegate type the program does not carry (or whose Invoke takes or returns a shape the conversion does not handle)
// throws the same PlatformNotSupportedException naming the type.
internal sealed class RuntimeDelegateDynamicInvokeReducer(
    ICalledMethodResolver calls,
    ITypeFinder types,
    ITypeDefinitionResolver definitions,
    IMethodRepository methods,
    IMethodInstanceResolver instances,
    IDelegateTypeRecognizer delegateTypes,
    INullableTypeResolver nullableTypes,
    IAttributeQueryBodyRewriter bodies) : IReachableProgramReducer
{
    private readonly ICalledMethodResolver _calls = calls ?? throw new ArgumentNullException(nameof(calls));
    private readonly ITypeFinder _types = types ?? throw new ArgumentNullException(nameof(types));
    private readonly ITypeDefinitionResolver _definitions = definitions ?? throw new ArgumentNullException(nameof(definitions));
    private readonly IMethodRepository _methods = methods ?? throw new ArgumentNullException(nameof(methods));
    private readonly IMethodInstanceResolver _instances = instances ?? throw new ArgumentNullException(nameof(instances));
    private readonly IDelegateTypeRecognizer _delegateTypes = delegateTypes ?? throw new ArgumentNullException(nameof(delegateTypes));
    private readonly INullableTypeResolver _nullableTypes = nullableTypes ?? throw new ArgumentNullException(nameof(nullableTypes));
    private readonly IAttributeQueryBodyRewriter _bodies = bodies ?? throw new ArgumentNullException(nameof(bodies));
    private MethodInstanceModel? _objectGetType;
    private MethodInstanceModel? _dynamicInvokeAny;
    private MethodInstanceModel? _dynamicInvokeDynamic;
    private MethodInstanceModel? _unsupported;
    private MethodInstanceModel? _unsupportedType;
    private string? _helperKey;

    // What each round lowered, by method, for the next round. An entry holds only while the program carries its
    // rewrite: a later closure build starts from the bodies as read.
    private readonly Dictionary<string, LoweredBody> _lowered = new(StringComparer.Ordinal);

    public ImmutableDictionary<string, CilMethodBody> Reduce(ReachableProgram program, ReachabilityRoots roots)
    {
        ArgumentNullException.ThrowIfNull(program);
        var delegateTypes = program.RuntimeTypes.Concat(program.AllocatedTypes)
            .Distinct()
            .Select(type => (Type: type, Invoke: Invoke(type)))
            .Where(candidate => candidate.Invoke is not null)
            .Select(candidate => (candidate.Type, candidate.Invoke!))
            .OrderBy(candidate => candidate.Type.CanonicalName, StringComparer.Ordinal)
            .ToImmutableArray();
        if (delegateTypes.IsEmpty)
        {
            return ImmutableDictionary<string, CilMethodBody>.Empty;
        }
        var result = ImmutableDictionary.CreateBuilder<string, CilMethodBody>(StringComparer.Ordinal);
        foreach (var method in program.Methods.Values.Concat(program.ConstructedMethods.Values)
            .DistinctBy(body => body.Method.CanonicalName))
        {
            var name = method.Method.CanonicalName;
            var previous = _lowered.GetValueOrDefault(name) is { } lowered && Carries(method.Body, lowered) ? lowered : null;
            var source = previous?.Source ?? method.Body;
            if (Lower(source, delegateTypes) is not { } next ||
                previous is not null && previous.Cases.SequenceEqual(next.Cases))
            {
                continue;
            }
            _lowered[name] = next;
            result.Add(name, next.Body);
        }
        WriteHelper(program, delegateTypes, result);
        return result.ToImmutable();
    }

    // The shared dispatcher: one non-generic body for every DynamicInvoke call site. It compares the delegate's
    // runtime type with each supported delegate type and calls DynamicInvokeAny with that type's Invoke.
    private void WriteHelper(ReachableProgram program,
        ImmutableArray<(CliTypeIdentity Type, MethodInstanceModel Invoke)> delegateTypes,
        ImmutableDictionary<string, CilMethodBody>.Builder result)
    {
        if (delegateTypes.IsEmpty)
        {
            return;
        }
        var helper = program.Methods.Values.FirstOrDefault(body =>
            body.Method.DeclaringType.FullName == "System.Runtime.CompilerServices.DelegateMetadata" &&
            body.Method.Definition.Name == "DynamicInvokeDynamic" &&
            body.Method.Signature.ParameterSignatureTypes.Length == 2);
        if (helper is null)
        {
            return;
        }
        var key = string.Join(";", delegateTypes.Select(type => type.Type.CanonicalName));
        if (_helperKey == key)
        {
            return;
        }
        _helperKey = key;
        result[helper.Method.CanonicalName] = HelperBody(helper.Body, delegateTypes);
    }

    private CilMethodBody HelperBody(CilMethodBody original,
        ImmutableArray<(CliTypeIdentity Type, MethodInstanceModel Invoke)> delegateTypes)
    {
        var instructions = ImmutableArray.CreateBuilder<CilInstruction>();
        var ends = ImmutableArray.CreateBuilder<int>();
        foreach (var (type, invoke) in delegateTypes)
        {
            Emit(CilOperation.LoadArgument, new CilOperand.Index(0));
            Emit(CilOperation.CallVirtual, new CilOperand.MethodInstance(ObjectGetType));
            Emit(CilOperation.LoadTypeToken, new CilOperand.TypeIdentity(type));
            Emit(CilOperation.MaterializeType, new CilOperand.TypeIdentity(type));
            Emit(CilOperation.CompareEqual, new CilOperand.None());
            var toNext = Emit(CilOperation.BranchIfFalse, new CilOperand.BranchTarget(0));
            Emit(CilOperation.LoadMethodToken, new CilOperand.MethodInstance(invoke));
            var generic = invoke.DeclaringType.Shape == CliTypeShape.GenericInstantiation;
            if (generic)
            {
                Emit(CilOperation.LoadTypeToken, new CilOperand.TypeIdentity(invoke.DeclaringType));
            }
            Emit(CilOperation.MaterializeMethod, new CilOperand.Index(generic ? 2 : 1));
            Emit(CilOperation.LoadArgument, new CilOperand.Index(0));
            Emit(CilOperation.LoadArgument, new CilOperand.Index(1));
            Emit(CilOperation.Call, new CilOperand.MethodInstance(DynamicInvokeAny));
            ends.Add(Emit(CilOperation.Branch, new CilOperand.BranchTarget(0)));
            Patch(toNext);
        }
        Emit(CilOperation.LoadArgument, new CilOperand.Index(0));
        Emit(CilOperation.CallVirtual, new CilOperand.MethodInstance(ObjectGetType));
        Emit(CilOperation.Call, new CilOperand.MethodInstance(UnsupportedType));
        Emit(CilOperation.Throw, new CilOperand.None());
        foreach (var end in ends)
        {
            Patch(end);
        }
        Emit(CilOperation.Return, new CilOperand.None());
        return original with
        {
            MaxStack = 3,
            Locals = [],
            LocalSignatureTypes = [],
            ExceptionRegions = [],
            PinnedLocals = [],
            ArrayBoundsProof = null,
            IntegerCheckProof = null,
            Instructions = [.. instructions],
        };

        int Emit(CilOperation operation, CilOperand operand)
        {
            var offset = instructions.Count;
            instructions.Add(new(offset, offset + 1, operation, operand));
            return offset;
        }

        void Patch(int index) => instructions[index] = instructions[index] with
        {
            Operand = new CilOperand.BranchTarget(instructions.Count),
        };
    }

    private bool Carries(CilMethodBody body, LoweredBody lowered) => !body.Instructions.Any(instruction =>
        lowered.Answered.Contains(instruction.SourceOffset) && DynamicInvoke(instruction) is not null);

    private LoweredBody? Lower(CilMethodBody body,
        ImmutableArray<(CliTypeIdentity Type, MethodInstanceModel Invoke)> delegateTypes)
    {
        var queries = body.Instructions.Where(instruction => DynamicInvoke(instruction) is not null).ToArray();
        if (queries.Length == 0)
        {
            return null;
        }
        var replacements = ImmutableDictionary.CreateBuilder<int, AttributeCilFragment>();
        var cases = ImmutableArray.CreateBuilder<string>();
        var answered = ImmutableHashSet.CreateBuilder<int>();
        var nextLocal = body.LocalSignatureTypes.Length;
        foreach (var instruction in queries)
        {
            if (DynamicInvoke(instruction) is not { } call)
            {
                continue;
            }
            var fragment = Fragment(call, nextLocal);
            replacements.Add(instruction.Offset, fragment);
            answered.Add(instruction.SourceOffset);
            cases.Add($"{instruction.Offset}:{string.Join(",", delegateTypes.Select(type => type.Type.CanonicalName))}");
            nextLocal += fragment.LocalTypes.Length;
        }
        return new(body, _bodies.Rewrite(body, replacements.ToImmutable()), cases.ToImmutable(),
            answered.ToImmutable());
    }

    // Every call site calls the one shared dispatcher; the switch and the delegate type list live in its body.
    private AttributeCilFragment Fragment(MethodInstanceModel call, int firstLocal) =>
        new([new(0, 1, CilOperation.Call, new CilOperand.MethodInstance(DynamicInvokeDynamic))], [], 2);

    // Delegate.DynamicInvoke, and its implementation the inliner may leave in its place (DynamicInvoke's body only
    // forwards to it), both take the object[] and answer object?.
    private MethodInstanceModel? DynamicInvoke(CilInstruction instruction) =>
        instruction.Operation is CilOperation.Call or CilOperation.CallVirtual &&
        _calls.Resolve(instruction) is { Definition: { IsStatic: false } } target &&
        target.DeclaringType.FullName == "System.Delegate" &&
        target.Definition.Name is "DynamicInvoke" or "DynamicInvokeImpl" &&
        target.Signature.ParameterTypes.Length == 1
            ? target
            : null;

    private MethodInstanceModel ObjectGetType => _objectGetType ??= Resolve(
        _types.FindType("System.Object").Methods.Select(_methods.GetMethod)
            .Single(method => method.Name == "GetType" && !method.IsStatic && method.Signature.ParameterTypes.Length == 0),
        0);

    private MethodInstanceModel Unsupported => _unsupported ??= Resolve(
        Metadata("System.Runtime.CompilerServices.DelegateMetadata").Methods.Select(_methods.GetMethod)
            .Single(method => method.Name == "UnknownDelegateType" && method.IsStatic &&
                method.Signature.ParameterTypes.Length == 1),
        0);

    private MethodInstanceModel DynamicInvokeDynamic => _dynamicInvokeDynamic ??= Resolve(
        Metadata("System.Runtime.CompilerServices.DelegateMetadata").Methods.Select(_methods.GetMethod)
            .Single(method => method.Name == "DynamicInvokeDynamic" && method.IsStatic &&
                method.Signature.ParameterSignatureTypes.Length == 2),
        0);

    private MethodInstanceModel UnsupportedType => _unsupportedType ??= Resolve(
        Metadata("System.Runtime.CompilerServices.DelegateMetadata").Methods.Select(_methods.GetMethod)
            .Single(method => method.Name == "UnknownDelegateType" && method.IsStatic &&
                method.Signature.ParameterSignatureTypes.Length == 1),
        0);

    private MethodInstanceModel DynamicInvokeAny => _dynamicInvokeAny ??= Resolve(
        Metadata("System.Runtime.CompilerServices.DelegateMetadata").Methods.Select(_methods.GetMethod)
            .Single(method => method.Name == "DynamicInvokeAny" && method.IsStatic &&
                method.Signature.ParameterTypes.Length == 3),
        0);

    private TypeDefinitionModel Metadata(string fullName) => _types.FindType(fullName);

    private MethodInstanceModel Resolve(MethodDefinitionModel definition, int genericArity) =>
        _instances.ResolveMethodInstance(definition.Key.Assembly, definition.Key.MetadataToken, definition.Name,
            genericArity);

    // A concrete delegate type whose Invoke takes and returns the shapes the argument conversion handles; its Invoke
    // method carries Invoke metadata through the case's method token.
    private MethodInstanceModel? Invoke(CliTypeIdentity type)
    {
        if (type.ContainsGenericParameters || type.Shape is not (CliTypeShape.Named or CliTypeShape.GenericInstantiation) ||
            !_delegateTypes.Recognize(type))
        {
            return null;
        }
        var definition = _definitions.ResolveTypeIdentity(type);
        var invoke = definition.Methods.Select(_methods.GetMethod)
            .FirstOrDefault(method => method.Name == "Invoke" && !method.IsStatic);
        if (invoke is null)
        {
            return null;
        }
        MethodInstanceModel instance;
        try
        {
            instance = _instances.ResolveMethodInstance(invoke.Key.Assembly, invoke.Key.MetadataToken, invoke.Name, 0,
                new CliGenericContext(type.TypeArguments, []));
        }
        catch (CompilerException)
        {
            return null;
        }
        return IsSupportedResult(instance.Signature.ReturnSignatureType) &&
            instance.Signature.ParameterSignatureTypes.All(IsSupportedParameter)
                ? instance
                : null;
    }

    private bool IsSupportedResult(CliTypeIdentity type)
    {
        if (type.StackKind == CliValueKind.Void)
        {
            return true;
        }
        if (_nullableTypes.Resolve(type) is { } underlying)
        {
            return !type.ContainsGenericParameters && underlying.StackKind is
                CliValueKind.I4 or CliValueKind.I8 or CliValueKind.F4 or CliValueKind.F8 or CliValueKind.NativeInt;
        }
        return IsSupportedDynamicValue(type, allowNullable: true);
    }

    private bool IsSupportedParameter(CliTypeIdentity type) =>
        type.StackKind != CliValueKind.ManagedAddress
            ? IsSupportedDynamicValue(type, allowNullable: false)
            : type.ElementType is { } element && IsSupportedDynamicValue(element, allowNullable: false);

    private bool IsSupportedDynamicValue(CliTypeIdentity type, bool allowNullable) =>
        !type.ContainsGenericParameters &&
        type.StackKind is CliValueKind.ManagedReference or CliValueKind.I4 or CliValueKind.I8 or
            CliValueKind.F4 or CliValueKind.F8 or CliValueKind.NativeInt or CliValueKind.ValueType &&
        (allowNullable || _nullableTypes.Resolve(type) is null);

    private sealed record LoweredBody(CilMethodBody Source, CilMethodBody Body, ImmutableArray<string> Cases,
        ImmutableHashSet<int> Answered);
}
