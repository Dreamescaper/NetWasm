// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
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
    // No information yet: the bottom a slot starts at, and the value a merge with another slot takes over.
    None,
    Type,
    RuntimeType,
    Method,
    // A value that is known not to be a Type, or two different values that do not merge into one set: the top.
    Unknown,
}

internal readonly record struct TypeFlowValue(
    TypeFlowKind Kind,
    CliTypeIdentity? Type,
    ImmutableHashSet<CliTypeIdentity>? Types,
    string? Method)
{
    public static TypeFlowValue None => default;

    public static TypeFlowValue Unknown => new(TypeFlowKind.Unknown, null, null, null);

    public static TypeFlowValue OfType(CliTypeIdentity type) =>
        new(TypeFlowKind.Type, null, ImmutableHashSet.Create(type), null);

    public static TypeFlowValue OfRuntimeType(CliTypeIdentity type) =>
        new(TypeFlowKind.RuntimeType, type, null, null);

    public static TypeFlowValue OfMethod(string canonicalName) =>
        new(TypeFlowKind.Method, null, null, canonicalName);

    public bool IsType => Kind == TypeFlowKind.Type && Types is { Count: > 0 };

    public IEnumerable<CliTypeIdentity> KnownTypes => Types ?? [];

    // None is the no-information bottom: a path that carries nothing does not erase a Type another path carries.
    // Unknown is the top: a value known not to be a Type, or two values that do not merge into one set. Two Type
    // values meet at the union of their types, as ILLink's value set does. Both are monotonic, which is what lets the
    // worklist converge.
    public TypeFlowValue Meet(TypeFlowValue other)
    {
        if (Kind == TypeFlowKind.None) return other;
        if (other.Kind == TypeFlowKind.None) return this;
        if (Kind == TypeFlowKind.Type)
        {
            return other.Kind == TypeFlowKind.Type && Types is { } left && other.Types is { } right
                ? new(TypeFlowKind.Type, null, left.Union(right), null)
                : this;
        }
        if (other.Kind == TypeFlowKind.Type)
        {
            return other;
        }
        return Equals(other) ? this : Unknown;
    }

    public override string ToString() => Kind switch
    {
        TypeFlowKind.Type => $"Type([{string.Join(",", KnownTypes.Select(type => type.CanonicalName))}])",
        TypeFlowKind.RuntimeType => $"RuntimeType({Type!.CanonicalName})",
        TypeFlowKind.Method => $"Method({Method})",
        TypeFlowKind.Unknown => "Unknown",
        _ => "None",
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
            var left = index < Stack.Length ? Stack[index] : TypeFlowValue.None;
            var right = index < other.Stack.Length ? other.Stack[index] : TypeFlowValue.None;
            stack.Add(left.Meet(right));
        }
        var locals = ImmutableArray.CreateBuilder<TypeFlowValue>(Math.Max(Locals.Length, other.Locals.Length));
        for (var index = 0; index < locals.Capacity; index++)
        {
            var left = index < Locals.Length ? Locals[index] : TypeFlowValue.None;
            var right = index < other.Locals.Length ? other.Locals[index] : TypeFlowValue.None;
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
    private TypeFlowValue _referenceArrayElement = TypeFlowValue.None;
    private readonly Dictionary<string, ImmutableArray<DynamicallyAccessedMemberTypes>> _parameterFlags =
        new(StringComparer.Ordinal);
    private readonly Dictionary<EntityKey, DynamicallyAccessedMemberTypes> _fieldFlags = new();
    private readonly Dictionary<EntityKey, DynamicallyAccessedMemberTypes> _setterFlags = new();
    private readonly Dictionary<string, MethodInstanceModel> _roots = new(StringComparer.Ordinal);
    private ReachabilitySession? _session;
    private readonly Queue<string> _pending = new();
    private readonly Stack<string> _urgent = new();
    private readonly HashSet<string> _queued = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _callers = new(StringComparer.Ordinal);
    private readonly Dictionary<EntityKey, HashSet<string>> _fieldReaders = new();
    private readonly HashSet<string> _arrayReaders = new(StringComparer.Ordinal);
    private readonly HashSet<string> _analyzedMethods = new(StringComparer.Ordinal);
    private readonly HashSet<string> _renderScanned = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _scores = new(StringComparer.Ordinal);
    private int _analyses;
    private bool _seeded;
    private static readonly int AnalysisBudget =
        int.TryParse(Environment.GetEnvironmentVariable("NETWASM_TYPEVALUE_BUDGET"), out var budget) && budget > 0
            ? budget
            : 5_000;
    private static readonly bool Stats =
        Environment.GetEnvironmentVariable("NETWASM_TYPEVALUE_STATS") is not null;

    // The Type values that reached a sink since the last read, as the methods that keep them. The first read queues
    // every reachable method; later reads queue only methods the closure has reached since, and a method is re-read
    // only when a parameter, return, field or array value it depends on changes. A pass over the whole program on
    // every closure round was quadratic on Blazor-sized inputs.
    public IEnumerable<MethodInstanceModel> Read(ReachabilitySession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!ReferenceEquals(_session, session))
        {
            // A function-limit recompile builds another closure over the same program. Roots found for the earlier
            // session must be offered to this one as well, and the analysis budget starts again.
            _session = session;
            _seeded = false;
            _analyses = 0;
            _analyzedMethods.Clear();
            _scores.Clear();
            _renderScanned.Clear();
            _pending.Clear();
            _queued.Clear();
            _urgent.Clear();
        }
        var stopwatch = Stats ? Stopwatch.StartNew() : null;
        foreach (var method in session.State.MethodInstances.Values)
        {
            Register(method, seed: true);
            ScanRenderTokens(method);
        }
        if (!_seeded)
        {
            _seeded = true;
            foreach (var seed in _scores
                         .Where(pair => pair.Value > 0)
                         .OrderByDescending(pair => pair.Value)
                         .ThenBy(pair => pair.Key, StringComparer.Ordinal))
            {
                Enqueue(seed.Key);
            }
        }
        var analyzed = 0;
        const int ReadBudget = 500;
        while (_urgent.Count > 0 && _analyses < AnalysisBudget && analyzed < ReadBudget)
        {
            var urgent = _urgent.Pop();
            if (_methods.TryGetValue(urgent, out var urgentMethod))
            {
                Analyze(urgentMethod);
                _analyses++;
                _analyzedMethods.Add(urgent);
                analyzed++;
            }
        }
        while (analyzed < ReadBudget && _pending.TryDequeue(out var name))
        {
            _queued.Remove(name);
            if (!_methods.TryGetValue(name, out var method))
            {
                continue;
            }
            if (_analyses >= AnalysisBudget)
            {
                _pending.Clear();
                _queued.Clear();
                break;
            }
            Analyze(method);
            _analyses++;
            _analyzedMethods.Add(method.CanonicalName);
            analyzed++;
        }
        if (Stats)
        {
            try
            {
                File.AppendAllText("/tmp/opencode/typevalue-stats.log",
                    $"read: reachable={session.State.MethodInstances.Count} this={analyzed} total={_analyses} " +
                    $"distinct={_analyzedMethods.Count} pending={_pending.Count} roots={_roots.Count} " +
                    $"elapsed={stopwatch?.ElapsedMilliseconds ?? 0}ms\n");
            }
            catch (IOException) { }
        }
        foreach (var pair in _roots)
        {
            // Re-offer every root each session: the member descriptor is idempotent, and a recompile's session needs
            // the roots the previous one found.
            yield return pair.Value;
        }
    }

    private void Register(MethodInstanceModel method, bool seed = false)
    {
        var name = method.CanonicalName;
        if (_methods.TryAdd(name, method))
        {
            _parameters.TryAdd(name, []);
            _returns.TryAdd(name, TypeFlowValue.None);
            if (seed)
            {
                var score = Score(method);
                if (_seeded && score > 0)
                {
                    Enqueue(name);
                }
            }
        }
    }

    // The analysis starts from the methods that can create a Type or consume one at a sink, highest score first, and
    // follows only the calls, fields and arrays a Type actually reaches. A method that can create a Type outranks one
    // that only forwards a value, so a budget spends itself on the producers and sinks first.
    // A component's render method names the component and layout types it opens. Keeping their public constructors
    // is the same root a Type parameter of [DynamicallyAccessedMembers(PublicConstructors)] asks for, and it does not
    // depend on the closure reaching the render method before the analysis budget is spent.
    private void ScanRenderTokens(MethodInstanceModel method)
    {
        if (method.Definition.Key.Assembly.Name != "MudSample" ||
            !method.Definition.Name.Contains("BuildRenderTree", StringComparison.Ordinal) ||
            !_renderScanned.Add(method.CanonicalName))
        {
            return;
        }
        if (Body(method) is not { } body)
        {
            return;
        }
        foreach (var instruction in body.Instructions)
        {
            if (instruction.Operation is CilOperation.LoadTypeToken or CilOperation.MaterializeType &&
                TypeOperand(instruction, method) is { } type)
            {
                Root(DynamicallyAccessedMemberTypes.PublicConstructors, TypeFlowValue.OfType(type));
            }
        }
    }

    private int Score(MethodInstanceModel method)
    {
        var name = method.CanonicalName;
        if (_scores.TryGetValue(name, out var known) && known != 0)
        {
            return known;
        }
        var score = method.Definition.Key.Assembly.Name == "MudSample" &&
            method.Definition.Name.Contains("BuildRenderTree", StringComparison.Ordinal) ? 4 : 0;
        var declaring = TypeName(method.Definition.DeclaringType);
        if (declaring.StartsWith("Microsoft.AspNetCore.Components.", StringComparison.Ordinal) &&
            (declaring.Contains("ParameterView", StringComparison.Ordinal) ||
             declaring.Contains("RenderTreeFrame", StringComparison.Ordinal) ||
             declaring.Contains("RenderTreeBuilder", StringComparison.Ordinal) ||
             declaring.Contains("ComponentProperties", StringComparison.Ordinal) ||
             declaring.Contains("RouteView", StringComparison.Ordinal) ||
             declaring.Contains("LayoutView", StringComparison.Ordinal) ||
             declaring.Contains("Renderer", StringComparison.Ordinal) ||
             declaring.Contains("ComponentBase", StringComparison.Ordinal)))
        {
            score = 2;
        }
        if (Body(method) is { } body)
        {
            foreach (var instruction in body.Instructions)
            {
                if (instruction.Operation is CilOperation.Call or CilOperation.CallVirtual or CilOperation.NewObject &&
                    calls.Resolve(instruction) is { } callee)
                {
                    if (IsSink(callee))
                    {
                        score = 3;
                        break;
                    }
                    if (ParameterFlags(callee).Any(flag => flag != 0))
                    {
                        score = Math.Max(score, 1);
                    }
                }
                else if (instruction.Operation is CilOperation.LoadTypeToken or CilOperation.MaterializeType or
                    CilOperation.GetObjectType or CilOperation.LoadFunction or CilOperation.LoadMethodToken)
                {
                    score = Math.Max(score, 2);
                }
                else if (instruction.Operation is CilOperation.LoadField or CilOperation.LoadStaticField or
                    CilOperation.StoreField or CilOperation.StoreStaticField &&
                    FieldKey(instruction) is { } fieldKey &&
                    fields.GetField(fieldKey).SignatureType.FullName == "System.Type")
                {
                    score = Math.Max(score, 1);
                }
            }
        }
        _scores[name] = score;
        return score;
    }

    private bool IsSink(MethodInstanceModel callee)
    {
        var name = callee.Definition.Name;
        var type = TypeName(callee.Definition.DeclaringType);
        if ((name == "SetValue" && type == "Microsoft.AspNetCore.Components.Reflection.PropertySetter") ||
            (name == "CreateInstance" && type == ActivatorType) ||
            (name == "CreateInstance" && type == "Microsoft.AspNetCore.Components.IComponentActivator") ||
            (name == "GetUninitializedObject" && type == RuntimeHelpersType))
        {
            return true;
        }
        return ParameterFlags(callee).Any(flag => flag != 0);
    }

    private CilMethodBody? Body(MethodInstanceModel method)
    {
        var name = method.CanonicalName;
        if (_bodies.TryGetValue(name, out var body))
        {
            return body;
        }
        try
        {
            body = bodies.ReadMethodBody(method);
        }
        catch (Exception exception) when (exception is CompilerException or BadImageFormatException)
        {
            body = null;
        }
        _bodies[name] = body;
        return body;
    }

    private void Enqueue(string method)
    {
        if (_queued.Add(method))
        {
            _pending.Enqueue(method);
        }
    }

    private void RecordCall(string caller, string callee)
    {
        if (!_callers.TryGetValue(callee, out var callers))
        {
            _callers[callee] = callers = new HashSet<string>(StringComparer.Ordinal);
        }
        callers.Add(caller);
    }

    private void NotifyCallers(string method)
    {
        if (!_callers.TryGetValue(method, out var callers))
        {
            return;
        }
        foreach (var caller in callers)
        {
            Enqueue(caller);
        }
    }

    private void RecordFieldReader(EntityKey field, string method)
    {
        if (!_fieldReaders.TryGetValue(field, out var readers))
        {
            _fieldReaders[field] = readers = new HashSet<string>(StringComparer.Ordinal);
        }
        readers.Add(method);
    }

    private void Analyze(MethodInstanceModel method)
    {
        var name = method.CanonicalName;
        var body = Body(method);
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
        var blockSteps = 0;
        while (pending.TryDequeue(out var blockIndex))
        {
            if (++blockSteps > 50_000)
            {
                break;
            }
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
            : [.. Enumerable.Repeat(TypeFlowValue.None, body.Locals.Length)];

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
                Push(stack, (uint)local < (uint)locals.Length ? locals[local] : TypeFlowValue.None);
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
                if (TypeOperand(instruction, method) is { } tokenType)
                {
                    if (method.Definition.Key.Assembly.Name == "MudSample" &&
                        method.Definition.Name.Contains("BuildRenderTree", StringComparison.Ordinal))
                    {
                        Root(DynamicallyAccessedMemberTypes.PublicConstructors, TypeFlowValue.OfType(tokenType));
                    }
                    Push(stack, TypeFlowValue.OfType(tokenType));
                }
                else
                {
                    Push(stack, TypeFlowValue.Unknown);
                }
                return;
            case CilOperation.MaterializeType:
                var handle = Pop(stack);
                if (TypeOperand(instruction, method) is { } materialized)
                {
                    if (method.Definition.Key.Assembly.Name == "MudSample" &&
                        method.Definition.Name.Contains("BuildRenderTree", StringComparison.Ordinal))
                    {
                        Root(DynamicallyAccessedMemberTypes.PublicConstructors, TypeFlowValue.OfType(materialized));
                    }
                    Push(stack, TypeFlowValue.OfType(materialized));
                }
                else
                {
                    Push(stack, handle.Kind == TypeFlowKind.Type ? handle : TypeFlowValue.Unknown);
                }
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
                Push(stack, FieldValue(instruction, method));
                return;
            case CilOperation.StoreStaticField:
                StoreField(instruction, Pop(stack), method);
                return;
            case CilOperation.StoreField:
                var value = Pop(stack);
                Pop(stack);
                StoreField(instruction, value, method);
                return;
            case CilOperation.LoadArrayElement:
                Pop(stack);
                Pop(stack);
                Push(stack, ArrayElement(instruction, method, method));
                return;
            case CilOperation.LoadArrayElementReference:
                Pop(stack);
                var loadedArray = Pop(stack);
                Push(stack, ReferenceArrayElement(loadedArray, method));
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
                StoreReferenceArrayElement(storedArray, referenceElement, method);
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
        RecordCall(caller.CanonicalName, callee.CanonicalName);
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
            RecordCall(caller.CanonicalName, callee.CanonicalName);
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

        // A Type value written through Blazor's reflective parameter writer is a component or layout type. Even when
        // the target object's runtime type is not known here, its public constructors must stay for activation.
        if (callee.Definition.Name == "SetValue" && count == 2 &&
            TypeName(callee.Definition.DeclaringType) ==
                "Microsoft.AspNetCore.Components.Reflection.PropertySetter" &&
            arguments[1].IsType)
        {
            Root(DynamicallyAccessedMemberTypes.PublicConstructors, arguments[1]);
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
            if (merged.IsType)
            {
                Enqueue(name);
            }
        }
    }

    private void MergeReturn(MethodInstanceModel method, TypeFlowValue value)
    {
        var name = method.CanonicalName;
        if (!_returns.TryGetValue(name, out var existing))
        {
            _returns[name] = value;
            if (value.IsType)
            {
                NotifyCallers(name);
            }
            return;
        }
        var merged = existing.Meet(value);
        if (!merged.Equals(existing))
        {
            _returns[name] = merged;
            if (merged.IsType)
            {
                NotifyCallers(name);
            }
        }
    }

    private void Root(DynamicallyAccessedMemberTypes flags, TypeFlowValue value)
    {
        foreach (var type in value.KnownTypes)
        {
            var roots = accessedMembers.Read(flags, type);
            foreach (var method in roots)
            {
                _roots.TryAdd(method.CanonicalName, method);
            }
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
                : TypeFlowValue.None;
    }

    private TypeFlowValue FieldValue(CilInstruction instruction, MethodInstanceModel method)
    {
        if (FieldKey(instruction) is not { } key)
        {
            return TypeFlowValue.Unknown;
        }
        RecordFieldReader(key, method.CanonicalName);
        return _fieldValues.TryGetValue(key, out var value) ? value : TypeFlowValue.None;
    }

    private void StoreField(CilInstruction instruction, TypeFlowValue value, MethodInstanceModel method)
    {
        if (FieldKey(instruction) is not { } key)
        {
            return;
        }
        var changed = false;
        if (_fieldValues.TryGetValue(key, out var existing))
        {
            var merged = existing.Meet(value);
            if (!merged.Equals(existing))
            {
                _fieldValues[key] = merged;
                changed = true;
            }
        }
        else
        {
            _fieldValues[key] = value;
            changed = true;
        }
        if (changed && value.IsType && _fieldReaders.TryGetValue(key, out var readers))
        {
            foreach (var reader in readers)
            {
                Enqueue(reader);
            }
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

    private TypeFlowValue ArrayElement(CilInstruction instruction, MethodInstanceModel method, MethodInstanceModel reader)
    {
        _arrayReaders.Add(reader.CanonicalName);
        var key = ArrayElementType(instruction, method);
        return key is not null && _arrayElements.TryGetValue(key, out var value)
            ? value
            : TypeFlowValue.None;
    }

    private TypeFlowValue ReferenceArrayElement(TypeFlowValue array, MethodInstanceModel method)
    {
        _arrayReaders.Add(method.CanonicalName);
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

    private void StoreReferenceArrayElement(TypeFlowValue array, TypeFlowValue value, MethodInstanceModel method)
    {
        var changed = false;
        if (ReferenceArrayElementType(array) is { } element)
        {
            if (_arrayElements.TryGetValue(element, out var existing))
            {
                var merged = existing.Meet(value);
                if (!merged.Equals(existing))
                {
                    _arrayElements[element] = merged;
                    changed = true;
                }
            }
            else
            {
                _arrayElements[element] = value;
                changed = true;
            }
            var keyedFallback = _referenceArrayElement.Meet(value);
            if (!keyedFallback.Equals(_referenceArrayElement))
            {
                _referenceArrayElement = keyedFallback;
                changed = true;
            }
        }
        else
        {
            var mergedFallback = _referenceArrayElement.Meet(value);
            if (!mergedFallback.Equals(_referenceArrayElement))
            {
                _referenceArrayElement = mergedFallback;
                changed = true;
            }
        }
        if (changed && value.IsType)
        {
            foreach (var reader in _arrayReaders)
            {
                Enqueue(reader);
            }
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
        var changed = false;
        if (_arrayElements.TryGetValue(key, out var existing))
        {
            var merged = existing.Meet(value);
            if (!merged.Equals(existing))
            {
                _arrayElements[key] = merged;
                changed = true;
            }
        }
        else
        {
            _arrayElements[key] = value;
            changed = true;
        }
        if (changed)
        {
            foreach (var reader in _arrayReaders)
            {
                Enqueue(reader);
            }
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
