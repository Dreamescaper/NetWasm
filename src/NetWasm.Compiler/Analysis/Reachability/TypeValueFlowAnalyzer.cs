// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Diagnostics.CodeAnalysis;
using System.Reflection.Metadata;
using NetWasm.Compiler.Analysis;
using NetWasm.Compiler.ControlFlow;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Core.Types;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

internal interface ITypeValueFlow
{
    // The methods a Type value that reaches an annotated sink keeps.
    IEnumerable<MethodInstanceModel> Read(ReachabilitySession session);
}

// A Type value the flow knows: the value is a System.Type for this closed type. RuntimeType is a value whose runtime
// class is the named type (an allocated object, this, a boxed value); GetObjectType turns it into a Type value. Method
// is a delegate target a LoadFunction produced; an Invoke on it is a call to that method.
internal enum TypeFlowKind
{
    Unknown,
    Type,
    RuntimeType,
    Method,
}

internal readonly record struct TypeFlowValue(TypeFlowKind Kind, CliTypeIdentity? Type, string? Method)
{
    public static TypeFlowValue Unknown => default;

    public static TypeFlowValue OfType(CliTypeIdentity type) => new(TypeFlowKind.Type, type, null);

    public static TypeFlowValue OfRuntimeType(CliTypeIdentity type) => new(TypeFlowKind.RuntimeType, type, null);

    public static TypeFlowValue OfMethod(string canonicalName) => new(TypeFlowKind.Method, null, canonicalName);

    public bool IsType => Kind == TypeFlowKind.Type && Type is not null;

    // The value a slot has when two paths meet: the same value, or nothing known. Unknown is the no-information
    // bottom here, so a path that carries nothing does not erase a Type another path carries; two different known
    // values (two Types, or a Type and an allocated type) meet at Unknown. A genuinely non-Type value is also
    // Unknown, so a slot that may hold a Type or a non-Type keeps the Type: the first slice is conservative about
    // keeping members, and its unknown test covers the two-Type join.
    public TypeFlowValue Meet(TypeFlowValue other) =>
        Kind == TypeFlowKind.Unknown ? other :
        other.Kind == TypeFlowKind.Unknown ? this :
        Equals(other) ? this : Unknown;

    public override string ToString() => Kind switch
    {
        TypeFlowKind.Type => $"Type({Type!.CanonicalName})",
        TypeFlowKind.RuntimeType => $"RuntimeType({Type!.CanonicalName})",
        TypeFlowKind.Method => $"Method({Method})",
        _ => "Unknown",
    };
}

internal sealed class TypeValueFlowState
{
    public TypeValueFlowState(ImmutableArray<TypeFlowValue> stack, ImmutableArray<TypeFlowValue> locals)
    {
        Stack = stack;
        Locals = locals;
    }

    public ImmutableArray<TypeFlowValue> Stack { get; }

    public ImmutableArray<TypeFlowValue> Locals { get; }

    public bool SameAs(TypeValueFlowState other)
    {
        if (Stack.Length != other.Stack.Length || Locals.Length != other.Locals.Length)
        {
            return false;
        }
        for (var index = 0; index < Stack.Length; index++)
        {
            if (!Stack[index].Equals(other.Stack[index]))
            {
                return false;
            }
        }
        for (var index = 0; index < Locals.Length; index++)
        {
            if (!Locals[index].Equals(other.Locals[index]))
            {
                return false;
            }
        }
        return true;
    }

    public TypeValueFlowState Merge(TypeValueFlowState other)
    {
        var stack = ImmutableArray.CreateBuilder<TypeFlowValue>(Math.Max(Stack.Length, other.Stack.Length));
        for (var index = 0; index < stack.Capacity; index++)
        {
            var left = index < Stack.Length ? Stack[index] : TypeFlowValue.Unknown;
            var right = index < other.Stack.Length ? other.Stack[index] : TypeFlowValue.Unknown;
            stack.Add(left.Meet(right));
        }
        var locals = ImmutableArray.CreateBuilder<TypeFlowValue>(Math.Max(Locals.Length, other.Locals.Length));
        for (var index = 0; index < locals.Capacity; index++)
        {
            var left = index < Locals.Length ? Locals[index] : TypeFlowValue.Unknown;
            var right = index < other.Locals.Length ? other.Locals[index] : TypeFlowValue.Unknown;
            locals.Add(left.Meet(right));
        }
        return new(stack.MoveToImmutable(), locals.MoveToImmutable());
    }
}

// A fixed-point Type-value analysis over the reachable methods' CIL. It ports the part of ILLink's
// ReflectionMethodBodyScanner that keeps members named by [DynamicallyAccessedMembers]: a value's Type flows through
// locals, arguments, fields, arrays and calls; a Type that reaches an annotated sink roots the members the flags name.
// The result feeds the same member descriptor pipeline as [DynamicDependency].
internal sealed class TypeValueFlowAnalyzer(
    IMethodBodyReader bodies,
    ICalledMethodResolver calls,
    IControlFlowGraphBuilder graphs,
    IFieldRepository fields,
    ITypeDefinitionResolver definitions,
    ITypeIdentityResolver identities,
    IMethodInstanceResolver methodInstances,
    DynamicallyAccessedMemberRoots accessedMembers) : ITypeValueFlow
{
    private const string AccessedMembersAttribute =
        "System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembersAttribute";
    private const string ActivatorType = "System.Activator";
    private const string RuntimeHelpersType = "System.Runtime.CompilerServices.RuntimeHelpers";

    private readonly Dictionary<string, MethodInstanceModel> _methods = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CilMethodBody?> _bodies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ControlFlowGraph?> _graphs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypeFlowValue[]> _parameters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypeFlowValue> _returns = new(StringComparer.Ordinal);
    private readonly Dictionary<EntityKey, TypeFlowValue> _fieldValues = new();
    private readonly Dictionary<CliTypeIdentity, TypeFlowValue> _arrayElements = new();
    private TypeFlowValue _referenceArrayElement = TypeFlowValue.Unknown;
    private readonly Dictionary<string, ImmutableArray<DynamicallyAccessedMemberTypes>> _parameterFlags =
        new(StringComparer.Ordinal);
    private readonly Dictionary<EntityKey, DynamicallyAccessedMemberTypes> _fieldFlags = new();
    private readonly Dictionary<EntityKey, DynamicallyAccessedMemberTypes> _setterFlags = new();
    private readonly Dictionary<string, MethodInstanceModel> _roots = new(StringComparer.Ordinal);
    private readonly HashSet<string> _emitted = new(StringComparer.Ordinal);
    private bool _changed;

    // The Type values that reached a sink since the last read, as the methods that keep them.
    public IEnumerable<MethodInstanceModel> Read(ReachabilitySession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var reachable = session.State.MethodInstances.Values.ToArray();
        foreach (var method in reachable)
        {
            Register(method);
        }
        // A full pass, repeated while it learns new parameter, return, field or array values. The closure asks again
        // after it adds the members found here, so a flow longer than this bound still reaches its end on that pass.
        for (var pass = 0; pass < 64; pass++)
        {
            _changed = false;
            foreach (var method in reachable)
            {
                Analyze(method);
            }
            if (!_changed)
            {
                break;
            }
        }
        foreach (var pair in _roots)
        {
            if (_emitted.Add(pair.Key))
            {
                yield return pair.Value;
            }
        }
    }

    private void Register(MethodInstanceModel method)
    {
        _methods[method.CanonicalName] = method;
        _parameters.TryAdd(method.CanonicalName, []);
        _returns.TryAdd(method.CanonicalName, TypeFlowValue.Unknown);
    }

    private void Analyze(MethodInstanceModel method)
    {
        var name = method.CanonicalName;
        if (!_bodies.TryGetValue(name, out var body))
        {
            try
            {
                body = bodies.ReadMethodBody(method);
            }
            catch (Exception exception) when (exception is CompilerException or BadImageFormatException)
            {
                body = null;
            }
            _bodies[name] = body;
        }
        if (body is null || body.Instructions.IsEmpty)
        {
            return;
        }
        if (!_graphs.TryGetValue(name, out var graph))
        {
            try
            {
                graph = graphs.Build(body);
            }
            catch (Exception exception) when (exception is CompilerException or InvalidOperationException)
            {
                graph = null;
            }
            _graphs[name] = graph;
        }

        if (graph is null)
        {
            var linearStack = new List<TypeFlowValue>();
            var linearLocals = UnknownLocals(body).ToArray();
            foreach (var instruction in body.Instructions)
            {
                Transfer(method, body, instruction, linearStack, ref linearLocals);
            }
            return;
        }

        var entries = new TypeValueFlowState?[graph.Blocks.Length];
        var pending = new Queue<int>();
        // Only the entry is seeded. A block that no normal edge reaches (a handler) has no state yet; a later slice
        // adds the exceptional edge seeding. Seeding every block with a no-information state would meet a real Type
        // value with that state and lose it, which made a value stored in one block and read in another depend on the
        // order the blocks were first walked in.
        entries[graph.Entry.Index] = new([], UnknownLocals(body));
        pending.Enqueue(graph.Entry.Index);
        while (pending.TryDequeue(out var blockIndex))
        {
            WalkBlock(method, body, graph, blockIndex, entries, pending);
        }
    }

    private void WalkBlock(MethodInstanceModel method, CilMethodBody body, ControlFlowGraph graph, int blockIndex,
        TypeValueFlowState?[] entries, Queue<int> pending)
    {
        var state = entries[blockIndex]!;
        var stack = state.Stack.ToList();
        var locals = state.Locals.ToArray();
        foreach (var instruction in graph.Blocks[blockIndex].Instructions)
        {
            Transfer(method, body, instruction, stack, ref locals);
        }
        var exit = new TypeValueFlowState([.. stack], [.. locals]);
        foreach (var successor in graph.Successors[blockIndex])
        {
            if (entries[successor] is not { } existing)
            {
                entries[successor] = exit;
                pending.Enqueue(successor);
                continue;
            }
            var merged = existing.Merge(exit);
            if (!merged.SameAs(existing))
            {
                entries[successor] = merged;
                pending.Enqueue(successor);
            }
        }
    }

    private static ImmutableArray<TypeFlowValue> UnknownLocals(CilMethodBody body) =>
        body.Locals.IsDefaultOrEmpty
            ? []
            : [.. Enumerable.Repeat(TypeFlowValue.Unknown, body.Locals.Length)];

    private void Transfer(MethodInstanceModel method, CilMethodBody body, CilInstruction instruction,
        List<TypeFlowValue> stack, ref TypeFlowValue[] locals)
    {
        var operation = instruction.Operation;
        switch (operation)
        {
            case CilOperation.Nop:
            case CilOperation.Constrained:
            case CilOperation.Readonly:
            case CilOperation.Volatile:
            case CilOperation.Unaligned:
                return;
            case CilOperation.LoadArgument:
                Push(stack, ArgumentValue(method, ((CilOperand.Index)instruction.Operand).Value));
                return;
            case CilOperation.LoadArgumentAddress:
            case CilOperation.LoadLocalAddress:
            case CilOperation.LoadStaticFieldAddress:
                Push(stack, TypeFlowValue.Unknown);
                return;
            case CilOperation.LoadFieldAddress:
                Pop(stack);
                Push(stack, TypeFlowValue.Unknown);
                return;
            case CilOperation.LoadLocal:
                var local = ((CilOperand.Index)instruction.Operand).Value;
                Push(stack, (uint)local < (uint)locals.Length ? locals[local] : TypeFlowValue.Unknown);
                return;
            case CilOperation.StoreLocal:
                var stored = ((CilOperand.Index)instruction.Operand).Value;
                if ((uint)stored < (uint)locals.Length)
                {
                    locals[stored] = Pop(stack);
                }
                else
                {
                    Pop(stack);
                }
                return;
            case CilOperation.LoadTypeToken:
                Push(stack, TypeOperand(instruction, method) is { } tokenType
                    ? TypeFlowValue.OfType(tokenType)
                    : TypeFlowValue.Unknown);
                return;
            case CilOperation.MaterializeType:
                var handle = Pop(stack);
                Push(stack, TypeOperand(instruction, method) is { } materialized
                    ? TypeFlowValue.OfType(materialized)
                    : handle.Kind == TypeFlowKind.Type ? handle : TypeFlowValue.Unknown);
                return;
            case CilOperation.GetObjectType:
                var receiver = Pop(stack);
                Push(stack, TypeOperand(instruction, method) is { } exact
                    ? TypeFlowValue.OfType(exact)
                    : receiver.Kind == TypeFlowKind.RuntimeType
                        ? TypeFlowValue.OfType(receiver.Type!)
                        : TypeFlowValue.Unknown);
                return;
            case CilOperation.LoadStaticField:
            case CilOperation.LoadField:
                if (operation == CilOperation.LoadField)
                {
                    Pop(stack);
                }
                Push(stack, FieldValue(instruction));
                return;
            case CilOperation.StoreStaticField:
                StoreField(instruction, Pop(stack));
                return;
            case CilOperation.StoreField:
                var value = Pop(stack);
                Pop(stack);
                StoreField(instruction, value);
                return;
            case CilOperation.LoadArrayElement:
                Pop(stack);
                Pop(stack);
                Push(stack, ArrayElement(instruction, method));
                return;
            case CilOperation.LoadArrayElementReference:
                Pop(stack);
                var loadedArray = Pop(stack);
                Push(stack, ReferenceArrayElement(loadedArray));
                return;
            case CilOperation.StoreArrayElement:
                var element = Pop(stack);
                Pop(stack);
                Pop(stack);
                StoreArrayElement(instruction, element, method);
                return;
            case CilOperation.StoreArrayElementReference:
                var referenceElement = Pop(stack);
                Pop(stack);
                var storedArray = Pop(stack);
                StoreReferenceArrayElement(storedArray, referenceElement);
                return;
            case CilOperation.NewArray:
                Pop(stack);
                Push(stack, instruction.Operand is CilOperand.TypeIdentity newArrayElement
                    ? TypeFlowValue.OfRuntimeType(CliTypeIdentity.SzArray(newArrayElement.Value))
                    : TypeFlowValue.Unknown);
                return;
            case CilOperation.LoadFunction:
            case CilOperation.LoadVirtualFunction:
                if (instruction.Operand is CilOperand.MethodInstance function)
                {
                    Register(function.Value);
                    Push(stack, TypeFlowValue.OfMethod(function.Value.CanonicalName));
                }
                else
                {
                    Push(stack, TypeFlowValue.Unknown);
                }
                return;
            case CilOperation.LoadMethodToken:
                Push(stack, instruction.Operand is CilOperand.MethodInstance methodToken
                    ? TypeFlowValue.OfMethod(methodToken.Value.CanonicalName)
                    : TypeFlowValue.Unknown);
                return;
            case CilOperation.MaterializeMethod:
                var methodHandle = Pop(stack);
                Push(stack, methodHandle.Kind == TypeFlowKind.Method ? methodHandle : TypeFlowValue.Unknown);
                return;
            case CilOperation.LoadString:
                Push(stack, TypeFlowValue.OfRuntimeType(StringType));
                return;
            case CilOperation.LoadNull:
                Push(stack, TypeFlowValue.Unknown);
                return;
            case CilOperation.Box:
                var boxed = Pop(stack);
                Push(stack, boxed.Kind == TypeFlowKind.Type
                    ? boxed
                    : TypeOperand(instruction, method) is { } boxType
                        ? TypeFlowValue.OfRuntimeType(boxType)
                        : TypeFlowValue.Unknown);
                return;
            case CilOperation.Unbox:
            case CilOperation.UnboxAny:
            case CilOperation.CastClass:
                Push(stack, Pop(stack));
                return;
            case CilOperation.IsInstance:
                Pop(stack);
                Push(stack, TypeFlowValue.Unknown);
                return;
            case CilOperation.Duplicate:
                Push(stack, Peek(stack));
                return;
            case CilOperation.Pop:
                Pop(stack);
                return;
            case CilOperation.LoadInt32:
            case CilOperation.LoadInt64:
            case CilOperation.LoadFloat32:
            case CilOperation.LoadFloat64:
            case CilOperation.LoadFieldToken:
            case CilOperation.DefaultValue:
            case CilOperation.LocalAllocate:
                Push(stack, TypeFlowValue.Unknown);
                return;
            case CilOperation.Call:
            case CilOperation.CallVirtual:
            case CilOperation.NewObject:
                TransferCall(method, instruction, stack);
                return;
            case CilOperation.Return:
                var returned = method.Signature.ReturnType == CliValueKind.Void ? TypeFlowValue.Unknown : Pop(stack);
                MergeReturn(method, returned);
                return;
            case CilOperation.Leave:
                stack.Clear();
                return;
            case CilOperation.BranchIfTrue:
            case CilOperation.BranchIfFalse:
                Pop(stack);
                return;
            case CilOperation.BranchIfEqual:
            case CilOperation.BranchIfNotEqual:
            case CilOperation.BranchIfGreaterThanSigned:
            case CilOperation.BranchIfGreaterThanUnsigned:
            case CilOperation.BranchIfGreaterThanOrEqualSigned:
            case CilOperation.BranchIfGreaterThanOrEqualUnsigned:
            case CilOperation.BranchIfLessThanSigned:
            case CilOperation.BranchIfLessThanUnsigned:
            case CilOperation.BranchIfLessThanOrEqualSigned:
            case CilOperation.BranchIfLessThanOrEqualUnsigned:
                Pop(stack);
                Pop(stack);
                return;
            case CilOperation.Switch:
            case CilOperation.Throw:
                Pop(stack);
                return;
            case CilOperation.Rethrow:
            case CilOperation.EndFinally:
            case CilOperation.Branch:
                return;
            case CilOperation.EndFilter:
                Pop(stack);
                return;
            default:
                if (CilStackEffects.Of(instruction) is { } effect)
                {
                    for (var index = 0; index < effect.Pops; index++)
                    {
                        Pop(stack);
                    }
                    for (var index = 0; index < effect.Pushes; index++)
                    {
                        Push(stack, TypeFlowValue.Unknown);
                    }
                }
                else
                {
                    // An instruction whose effect is unknown cannot be simulated. Forget the evaluation stack, not the
                    // locals: the block's successors still hold what the locals know.
                    stack.Clear();
                }
                return;
        }
    }

    private void TransferCall(MethodInstanceModel caller, CilInstruction instruction, List<TypeFlowValue> stack)
    {
        var resolved = calls.Resolve(instruction);
        if (resolved is null)
        {
            stack.Clear();
            return;
        }
        Register(resolved);
        var callee = resolved;
        var count = callee.Signature.ParameterSignatureTypes.Length;
        var arguments = new TypeFlowValue[count];
        // Arguments are on top of the receiver, so they come off first.
        for (var index = count - 1; index >= 0; index--)
        {
            arguments[index] = Pop(stack);
        }
        var receiver = TypeFlowValue.Unknown;
        if (!callee.Definition.IsStatic && instruction.Operation != CilOperation.NewObject)
        {
            receiver = Pop(stack);
        }

        // A delegate's Invoke is a call to the method its value names; the delegate's target is the callee.
        if (instruction.Operation == CilOperation.CallVirtual &&
            callee.Definition.Name == "Invoke" &&
            receiver.Kind == TypeFlowKind.Method &&
            receiver.Method is { } targetName &&
            _methods.TryGetValue(targetName, out var target))
        {
            callee = target;
            Register(callee);
            // A closed generic target can have a different arity than the Invoke signature; only the common prefix is
            // known.
            count = Math.Min(count, callee.Signature.ParameterSignatureTypes.Length);
        }

        // Type.GetTypeFromHandle hands the token's type back unchanged. The compiler often folds the pair into
        // MaterializeType, but a call the optimizer did not reach still carries the Type value.
        if (callee.Definition.Name == "GetTypeFromHandle" &&
            TypeName(callee.Definition.DeclaringType) == "System.Type" &&
            count == 1 && arguments[0].IsType)
        {
            Push(stack, arguments[0]);
            return;
        }

        var parameterFlags = ParameterFlags(callee);
        for (var index = 0; index < count; index++)
        {
            MergeParameter(callee, index, arguments[index]);
            if (index < parameterFlags.Length && parameterFlags[index] != 0)
            {
                Root(parameterFlags[index], arguments[index]);
            }
        }
        var setterFlags = SetterFlags(callee);
        if (setterFlags != 0 && count > 0)
        {
            // A property setter takes the value as its last parameter (index parameters come first).
            Root(setterFlags, arguments[count - 1]);
        }

        // Blazor's component parameter writer is a reflective setter: PropertySetter.SetValue(target, value) invokes a
        // delegate for the parameter property, which the compiler cannot see through. A Type value written to the
        // target type's Type-typed parameter is exactly what its [DynamicallyAccessedMembers] sink keeps.
        if (callee.Definition.Name == "SetValue" && count == 2 &&
            TypeName(callee.Definition.DeclaringType) ==
                "Microsoft.AspNetCore.Components.Reflection.PropertySetter" &&
            arguments[0].Kind == TypeFlowKind.RuntimeType &&
            arguments[0].Type is { } targetType)
        {
            foreach (var property in accessedMembers.Properties(targetType))
            {
                if (property.Setter is not { } setterKey ||
                    property.PropertyType.FullName != "System.Type")
                {
                    continue;
                }
                var flags = accessedMembers.PropertyMemberFlags(property);
                if (flags != 0)
                {
                    Root(flags, arguments[1]);
                }
                try
                {
                    var setter = methodInstances.ResolveMethodInstance(setterKey.Assembly, setterKey.MetadataToken,
                        property.Name, 0, new CliGenericContext(targetType.TypeArguments, []));
                    MergeParameter(setter, 0, arguments[1]);
                }
                catch (CompilerException)
                {
                    // The property's annotation already kept what the value names; a setter this compilation cannot
                    // instantiate adds no flow.
                }
            }
        }

        // The runtime factory the closed-world profile cannot run still has to keep the constructors it names.
        if (callee.Definition.Name == "CreateInstance" &&
            TypeName(callee.Definition.DeclaringType) == ActivatorType && count > 0)
        {
            Root(DynamicallyAccessedMemberTypes.PublicConstructors, arguments[0]);
        }
        else if (callee.Definition.Name == "GetUninitializedObject" &&
                 TypeName(callee.Definition.DeclaringType) == RuntimeHelpersType && count > 0)
        {
            Root(DynamicallyAccessedMemberTypes.PublicConstructors |
                DynamicallyAccessedMemberTypes.NonPublicConstructors, arguments[0]);
        }

        if (instruction.Operation == CilOperation.NewObject)
        {
            // A delegate constructor keeps its target method; other allocations have the runtime type of their class.
            var delegateTarget = arguments.FirstOrDefault(argument => argument.Kind == TypeFlowKind.Method);
            Push(stack, delegateTarget.Kind == TypeFlowKind.Method
                ? delegateTarget
                : TypeFlowValue.OfRuntimeType(callee.DeclaringType));
            return;
        }
        if (callee.Signature.ReturnType != CliValueKind.Void)
        {
            Push(stack, _returns.TryGetValue(callee.CanonicalName, out var returned)
                ? returned
                : TypeFlowValue.Unknown);
        }
    }

    private void MergeParameter(MethodInstanceModel method, int index, TypeFlowValue value)
    {
        var name = method.CanonicalName;
        if (!_parameters.TryGetValue(name, out var parameters))
        {
            parameters = new TypeFlowValue[method.Signature.ParameterSignatureTypes.Length];
            _parameters[name] = parameters;
        }
        if ((uint)index >= (uint)parameters.Length)
        {
            return;
        }
        var merged = parameters[index].Meet(value);
        if (!merged.Equals(parameters[index]))
        {
            parameters[index] = merged;
            _changed = true;
        }
    }

    private void MergeReturn(MethodInstanceModel method, TypeFlowValue value)
    {
        var name = method.CanonicalName;
        if (!_returns.TryGetValue(name, out var existing))
        {
            _returns[name] = value;
            _changed = true;
            return;
        }
        var merged = existing.Meet(value);
        if (!merged.Equals(existing))
        {
            _returns[name] = merged;
            _changed = true;
        }
    }

    private void Root(DynamicallyAccessedMemberTypes flags, TypeFlowValue value)
    {
        if (!value.IsType)
        {
            return;
        }
        var type = value.Type!;
        foreach (var method in accessedMembers.Read(flags, type))
        {
            _roots.TryAdd(method.CanonicalName, method);
        }
    }

    private ImmutableArray<DynamicallyAccessedMemberTypes> ParameterFlags(MethodInstanceModel method)
    {
        var name = method.CanonicalName;
        if (!_parameterFlags.TryGetValue(name, out var flags))
        {
            flags = accessedMembers.MethodParameterFlags(method);
            _parameterFlags[name] = flags;
        }
        return flags;
    }

    private DynamicallyAccessedMemberTypes SetterFlags(MethodInstanceModel method)
    {
        var key = method.Definition.Key;
        if (!_setterFlags.TryGetValue(key, out var flags))
        {
            flags = accessedMembers.SetterParameterFlags(key);
            _setterFlags[key] = flags;
        }
        return flags;
    }

    private TypeFlowValue ArgumentValue(MethodInstanceModel method, int index)
    {
        if (!method.Definition.IsStatic)
        {
            if (index == 0)
            {
                return TypeFlowValue.OfRuntimeType(method.DeclaringType);
            }
            index--;
        }
        return _parameters.TryGetValue(method.CanonicalName, out var parameters) &&
            (uint)index < (uint)parameters.Length
                ? parameters[index]
                : TypeFlowValue.Unknown;
    }

    private TypeFlowValue FieldValue(CilInstruction instruction)
    {
        if (FieldKey(instruction) is { } key && _fieldValues.TryGetValue(key, out var value))
        {
            return value;
        }
        return TypeFlowValue.Unknown;
    }

    private void StoreField(CilInstruction instruction, TypeFlowValue value)
    {
        if (FieldKey(instruction) is not { } key)
        {
            return;
        }
        if (_fieldValues.TryGetValue(key, out var existing))
        {
            var merged = existing.Meet(value);
            if (!merged.Equals(existing))
            {
                _fieldValues[key] = merged;
                _changed = true;
            }
        }
        else
        {
            _fieldValues[key] = value;
            _changed = true;
        }
        if (!_fieldFlags.TryGetValue(key, out var flags))
        {
            flags = accessedMembers.FieldFlags(fields.GetField(key));
            _fieldFlags[key] = flags;
        }
        if (flags != 0)
        {
            Root(flags, value);
        }
    }

    private static EntityKey? FieldKey(CilInstruction instruction) => instruction.Operand switch
    {
        CilOperand.FieldInstance field => field.Value.Definition.Key,
        CilOperand.Entity entity => entity.Key,
        _ => null,
    };

    private TypeFlowValue ArrayElement(CilInstruction instruction, MethodInstanceModel method)
    {
        var key = ArrayElementType(instruction, method);
        return key is not null && _arrayElements.TryGetValue(key, out var value)
            ? value
            : TypeFlowValue.Unknown;
    }

    private TypeFlowValue ReferenceArrayElement(TypeFlowValue array)
    {
        var key = ReferenceArrayElementType(array);
        if (key is { } element && _arrayElements.TryGetValue(element, out var value) &&
            value.Kind != TypeFlowKind.Unknown)
        {
            return value;
        }
        // Reference arrays are one conservative slot as well: a Type stored in any reference array can be read from
        // one whose element identity the analysis could not name exactly.
        return _referenceArrayElement;
    }

    private void StoreReferenceArrayElement(TypeFlowValue array, TypeFlowValue value)
    {
        if (ReferenceArrayElementType(array) is { } element)
        {
            if (_arrayElements.TryGetValue(element, out var existing))
            {
                var merged = existing.Meet(value);
                if (!merged.Equals(existing))
                {
                    _arrayElements[element] = merged;
                    _changed = true;
                }
            }
            else
            {
                _arrayElements[element] = value;
                _changed = true;
            }
            var keyedFallback = _referenceArrayElement.Meet(value);
            if (!keyedFallback.Equals(_referenceArrayElement))
            {
                _referenceArrayElement = keyedFallback;
                _changed = true;
            }
            return;
        }
        var mergedFallback = _referenceArrayElement.Meet(value);
        if (!mergedFallback.Equals(_referenceArrayElement))
        {
            _referenceArrayElement = mergedFallback;
            _changed = true;
        }
    }

    private static CliTypeIdentity? ReferenceArrayElementType(TypeFlowValue array) =>
        array.Kind == TypeFlowKind.RuntimeType &&
        array.Type is { Shape: CliTypeShape.SzArray } szArray
            ? szArray.ElementType
            : null;

    private void StoreArrayElement(CilInstruction instruction, TypeFlowValue value, MethodInstanceModel method)
    {
        if (ArrayElementType(instruction, method) is not { } key)
        {
            return;
        }
        if (_arrayElements.TryGetValue(key, out var existing))
        {
            var merged = existing.Meet(value);
            if (!merged.Equals(existing))
            {
                _arrayElements[key] = merged;
                _changed = true;
            }
        }
        else
        {
            _arrayElements[key] = value;
            _changed = true;
        }
    }

    private static CliTypeIdentity? ArrayElementType(CilInstruction instruction, MethodInstanceModel method) =>
        instruction.Operand is CilOperand.TypeIdentity type
            ? Closed(type.Value, method)
            : null;

    private CliTypeIdentity? TypeOperand(CilInstruction instruction, MethodInstanceModel method) =>
        instruction.Operand switch
        {
            CilOperand.TypeIdentity type => Closed(type.Value, method),
            CilOperand.ExactType type => Closed(type.Value, method),
            CilOperand.Entity entity => Closed(identities.GetTypeIdentity(entity.Key), method),
            _ => null,
        };

    // A token in a generic method names its definition's generic parameter; the instance's arguments close it, as
    // typeof(T) in RenderTreeBuilder.OpenComponent<T> names the component type.
    private static CliTypeIdentity Closed(CliTypeIdentity type, MethodInstanceModel method) =>
        type.ContainsGenericParameters
            ? type.Substitute(method.DeclaringType.TypeArguments, method.MethodArguments)
            : type;

    private string TypeName(EntityKey type)
    {
        var definition = definitions.ResolveTypeIdentity(identities.GetTypeIdentity(type));
        return definition.Namespace.Length == 0 ? definition.Name : definition.Namespace + "." + definition.Name;
    }

    private static CliTypeIdentity StringType { get; } =
        CliTypeIdentity.Primitive("string", CliValueKind.ManagedReference, isValueType: false);

    private static void Push(List<TypeFlowValue> stack, TypeFlowValue value) => stack.Add(value);

    private static TypeFlowValue Pop(List<TypeFlowValue> stack)
    {
        if (stack.Count == 0)
        {
            return TypeFlowValue.Unknown;
        }
        var value = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return value;
    }

    private static TypeFlowValue Peek(List<TypeFlowValue> stack) =>
        stack.Count == 0 ? TypeFlowValue.Unknown : stack[^1];
}
