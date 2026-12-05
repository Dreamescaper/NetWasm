// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using NetWasm.Compiler.Analysis.Attributes;
using NetWasm.Compiler.Analysis.Constants;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Core.IntermediateRepresentation.Attributes;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

// Builder: run-time member reflection (Type.GetProperties, GetConstructors, GetMethods, a member's or parameter's
// attributes, a method's parameters) answers from four CoreLib tables in System.Reflection.RuntimeTypeMembers, whose
// bodies this writes once the program reaches them:
//
//     MethodBase[] DeclaredPropertyAccessors(Type type)       // one accessor of each kept property the type declares
//     MethodBase[] DeclaredMethods(Type type)                 // each kept method and constructor the type declares
//     Attribute[]? DeclaredAttributes(MethodBase key, int position)
//         // the attributes, newly built, of the property keyed by its accessor (position -2), of the method itself (-1),
//         // or of its parameter at position; null when one of them cannot be built here
//     RuntimeParameterRecord[]? DeclaredParameters(MethodBase method)   // each parameter's name, flags and default
//
// each a chain of comparisons of its arguments with each kept member, as
//
//     if (type == typeof(A)) return [get_X, set_Y, ...];
//     ...
//     return [];
//
// A property's key accessor is its getter, or its setter when it has none. The kept members are the closure's
// (MethodDescriptors and PropertyDescriptors), which grow with the program, so each round writes a table again when the
// set has changed. The members' descriptors are already kept; the attribute constructors this names are reached from
// the body.
internal sealed class RuntimeTypeMemberTableReducer(MemberAttributeConstructions? attributes) : IReachableProgramReducer
{
    private const string OwnerType = "System.Reflection.RuntimeTypeMembers";
    private const string AccessorTable = "DeclaredPropertyAccessors";
    private const string MethodTable = "DeclaredMethods";
    private const string AttributeTable = "DeclaredAttributes";
    private const string ParameterTable = "DeclaredParameters";
    private const int PropertyPosition = -2;
    private const int MemberPosition = -1;

    // What each table's written body holds, by its method, for the next round.
    private readonly Dictionary<string, string> _written = new(StringComparer.Ordinal);
    // The tables whose last key wrote no case, so CoreLib's body stands.
    private readonly HashSet<string> _empty = new(StringComparer.Ordinal);

    public ImmutableDictionary<string, CilMethodBody> Reduce(ReachableProgram program, ReachabilityRoots roots)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(roots);
        var tables = program.Methods.Values
            .Where(body => body.Method.DeclaringType.FullName == OwnerType &&
                body.Method.Definition.Name is AccessorTable or MethodTable or AttributeTable or ParameterTable)
            .ToArray();
        if (tables.Length == 0)
        {
            return ImmutableDictionary<string, CilMethodBody>.Empty;
        }
        var properties = program.PropertyDescriptors.Values
            .Where(property => (property.Getter ?? property.Setter) is not null)
            .OrderBy(property => property.CanonicalName, StringComparer.Ordinal)
            .ToImmutableArray();
        var methods = program.MethodDescriptors.Values
            .Where(method => !method.DeclaringType.ContainsGenericParameters && method.MethodArguments.IsEmpty &&
                method.Definition.GenericArity == 0 && method.Definition.Name != ".cctor")
            .OrderBy(method => method.CanonicalName, StringComparer.Ordinal)
            .ToImmutableArray();
        var key = string.Join(";", properties.Select(property => property.CanonicalName)) + "|" +
            string.Join(";", methods.Select(method => method.CanonicalName));
        var result = ImmutableDictionary.CreateBuilder<string, CilMethodBody>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            var name = table.Method.CanonicalName;
            if (_written.GetValueOrDefault(name) == key && (Carries(table.Body) || _empty.Contains(name)))
            {
                continue;
            }
            var element = table.Method.Signature.ReturnSignatureType.ElementType ??
                throw new InvalidOperationException($"{OwnerType}.{table.Method.Definition.Name} must return an array.");
            var writer = new TableWriter(element);
            switch (table.Method.Definition.Name)
            {
                case AccessorTable:
                    WriteByType(writer, properties.Select(property => (property.DeclaringType, Key(property))));
                    break;
                case MethodTable:
                    WriteByType(writer, methods.Select(method => (method.DeclaringType, method)));
                    break;
                case AttributeTable when attributes is not null:
                    WriteAttributes(writer, properties, methods, attributes);
                    break;
                case ParameterTable when attributes?.ParameterRecordConstructor is { } record:
                    WriteParameters(writer, methods, attributes, record);
                    break;
                default:
                    continue;
            }
            _written[name] = key;
            // A table without cases is CoreLib's own body.
            if (writer.Cases == 0)
            {
                _empty.Add(name);
            }
            else
            {
                _empty.Remove(name);
                result.Add(name, writer.Body(table.Body));
            }
        }
        return result.ToImmutable();
    }

    private static void WriteByType(TableWriter writer, IEnumerable<(CliTypeIdentity Type, MethodInstanceModel Member)> members)
    {
        foreach (var group in members.GroupBy(member => member.Type)
            .OrderBy(group => group.Key.CanonicalName, StringComparer.Ordinal))
        {
            writer.Case(
                () =>
                {
                    writer.Emit(CilOperation.LoadTypeToken, new CilOperand.TypeIdentity(group.Key));
                    writer.Emit(CilOperation.MaterializeType, new CilOperand.TypeIdentity(group.Key));
                },
                null,
                () => writer.Array([.. group.Select(member => (Action)(() => writer.Member(member.Member)))]));
        }
        writer.Otherwise(() => writer.Array([]));
    }

    private static void WriteAttributes(TableWriter writer, ImmutableArray<PropertyInstanceModel> properties,
        ImmutableArray<MethodInstanceModel> methods, MemberAttributeConstructions attributes)
    {
        foreach (var property in properties)
        {
            Entry(Key(property), PropertyPosition, attributes.Plan(property));
        }
        foreach (var method in methods)
        {
            Entry(method, MemberPosition, attributes.Plan(method));
            for (var position = 0; position < method.Signature.ParameterSignatureTypes.Length; position++)
            {
                Entry(method, position, attributes.Plan(method, position));
            }
        }
        writer.Otherwise(() => writer.Array([]));

        void Entry(MethodInstanceModel key, int position, ImmutableArray<AttributeConstructionPlan>? plans)
        {
            if (plans is { IsEmpty: true })
            {
                return;
            }
            writer.Case(
                () => writer.Member(key),
                position,
                () =>
                {
                    if (plans is not { } built)
                    {
                        writer.Emit(CilOperation.LoadNull, new CilOperand.None());
                        return;
                    }
                    writer.Array([.. built.Select(plan => (Action)(() => writer.Fragment(attributes.Build(plan, writer.NextLocal))))]);
                });
        }
    }

    private static void WriteParameters(TableWriter writer, ImmutableArray<MethodInstanceModel> methods,
        MemberAttributeConstructions attributes, MethodInstanceModel record)
    {
        foreach (var method in methods.Where(method => !method.Signature.ParameterSignatureTypes.IsEmpty))
        {
            var parameters = attributes.Parameters(method);
            writer.Case(
                () => writer.Member(method),
                null,
                () => writer.Array([.. parameters.Select(parameter => (Action)(() =>
                {
                    if (parameter.Name is { } name)
                    {
                        writer.Emit(CilOperation.LoadString, new CilOperand.UserString(name));
                    }
                    else
                    {
                        writer.Emit(CilOperation.LoadNull, new CilOperand.None());
                    }
                    writer.Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(parameter.Attributes));
                    writer.Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(parameter.HasConstant ? 1 : 0));
                    EmitDefault(writer, attributes, parameter);
                    writer.Emit(CilOperation.NewObject, new CilOperand.MethodInstance(record));
                }))]));
        }
        writer.Otherwise(() => writer.Emit(CilOperation.LoadNull, new CilOperand.None()));
    }

    // The parameter's constant default as an object: null without one, or of a class type.
    private static void EmitDefault(TableWriter writer, MemberAttributeConstructions attributes, ParameterMetadata parameter)
    {
        switch (parameter.ConstantValue)
        {
            case null:
                writer.Emit(CilOperation.LoadNull, new CilOperand.None());
                return;
            case string text:
                writer.Emit(CilOperation.LoadString, new CilOperand.UserString(text));
                return;
        }
        if (attributes.ConstantType(parameter.ConstantType) is not { } boxed)
        {
            writer.Emit(CilOperation.LoadNull, new CilOperand.None());
            return;
        }
        switch (parameter.ConstantValue)
        {
            case bool value: writer.Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(value ? 1 : 0)); break;
            case char value: writer.Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(value)); break;
            case sbyte value: writer.Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(value)); break;
            case byte value: writer.Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(value)); break;
            case short value: writer.Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(value)); break;
            case ushort value: writer.Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(value)); break;
            case int value: writer.Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(value)); break;
            case uint value: writer.Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(unchecked((int)value))); break;
            case long value: writer.Emit(CilOperation.LoadInt64, new CilOperand.ConstantI8(value)); break;
            case ulong value: writer.Emit(CilOperation.LoadInt64, new CilOperand.ConstantI8(unchecked((long)value))); break;
            case float value: writer.Emit(CilOperation.LoadFloat32, new CilOperand.ConstantF4(value)); break;
            case double value: writer.Emit(CilOperation.LoadFloat64, new CilOperand.ConstantF8(value)); break;
            default: writer.Emit(CilOperation.LoadNull, new CilOperand.None()); return;
        }
        writer.Emit(CilOperation.Box, new CilOperand.TypeIdentity(boxed));
    }

    // The accessor the tables key a property by.
    private static MethodInstanceModel Key(PropertyInstanceModel property) => (property.Getter ?? property.Setter)!;

    // Whether the program's body is one this wrote: every case reads the argument, which CoreLib's bodies do not.
    private static bool Carries(CilMethodBody body) =>
        body.Instructions.Any(instruction => instruction.Operation == CilOperation.LoadArgument);

    // Writes a body of cases comparing argument 0 (and, where a case names one, argument 1 with a position) with the
    // values each case pushes, each returning its value.
    private sealed class TableWriter(CliTypeIdentity element)
    {
        private readonly List<CilInstruction> _instructions = [];
        private readonly List<CliTypeIdentity> _locals = [];
        private int _maxStack = 2;
        private int _stack;

        public int NextLocal => _locals.Count;

        public int Cases { get; private set; }

        public void Case(Action key, int? position, Action value)
        {
            Cases++;
            Emit(CilOperation.LoadArgument, new CilOperand.Index(0));
            key();
            Emit(CilOperation.CompareEqual, new CilOperand.None());
            var toNext = new List<int> { Emit(CilOperation.BranchIfFalse, new CilOperand.BranchTarget(0)) };
            if (position is { } index)
            {
                Emit(CilOperation.LoadArgument, new CilOperand.Index(1));
                Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(index));
                Emit(CilOperation.CompareEqual, new CilOperand.None());
                toNext.Add(Emit(CilOperation.BranchIfFalse, new CilOperand.BranchTarget(0)));
            }
            value();
            Emit(CilOperation.Return, new CilOperand.None());
            foreach (var branch in toNext)
            {
                _instructions[branch] = _instructions[branch] with { Operand = new CilOperand.BranchTarget(_instructions.Count) };
            }
        }

        public void Otherwise(Action value)
        {
            value();
            Emit(CilOperation.Return, new CilOperand.None());
        }

        // A new array of the table's element type holding each value in turn.
        public void Array(ImmutableArray<Action> values)
        {
            Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(values.Length));
            Emit(CilOperation.NewArray, new CilOperand.TypeIdentity(element));
            for (var index = 0; index < values.Length; index++)
            {
                Emit(CilOperation.Duplicate, new CilOperand.None());
                Emit(CilOperation.LoadInt32, new CilOperand.ConstantI4(index));
                values[index]();
                Emit(CilOperation.StoreArrayElementReference, new CilOperand.None());
            }
        }

        // The member's MethodBase, as MethodBase.GetMethodFromHandle(handle[, declaringType]) gives it.
        public void Member(MethodInstanceModel member)
        {
            Emit(CilOperation.LoadMethodToken, new CilOperand.MethodInstance(member));
            var generic = member.DeclaringType.Shape == CliTypeShape.GenericInstantiation;
            if (generic)
            {
                Emit(CilOperation.LoadTypeToken, new CilOperand.TypeIdentity(member.DeclaringType));
            }
            Emit(CilOperation.MaterializeMethod, new CilOperand.Index(generic ? 2 : 1));
        }

        // A fragment that leaves one value, its locals numbered from NextLocal and its branches relative to its start.
        public void Fragment(AttributeCilFragment fragment)
        {
            _locals.AddRange(fragment.LocalTypes);
            var start = _instructions.Count;
            foreach (var instruction in fragment.Instructions)
            {
                var offset = _instructions.Count;
                _instructions.Add(instruction with
                {
                    Offset = offset,
                    NextOffset = offset + 1,
                    Operand = instruction.Operand is CilOperand.BranchTarget target
                        ? new CilOperand.BranchTarget(start + target.Offset)
                        : instruction.Operand,
                });
            }
            _maxStack = Math.Max(_maxStack, _stack + fragment.MaxStack);
            _stack++;
        }

        public int Emit(CilOperation operation, CilOperand operand)
        {
            var offset = _instructions.Count;
            _instructions.Add(new(offset, offset + 1, operation, operand));
            _stack += operation switch
            {
                CilOperation.LoadArgument or CilOperation.LoadTypeToken or CilOperation.LoadMethodToken or
                    CilOperation.LoadInt32 or CilOperation.LoadInt64 or CilOperation.LoadFloat32 or
                    CilOperation.LoadFloat64 or CilOperation.LoadString or CilOperation.LoadNull or
                    CilOperation.Duplicate => 1,
                CilOperation.CompareEqual or CilOperation.BranchIfFalse or CilOperation.Return => -1,
                CilOperation.MaterializeMethod when operand is CilOperand.Index { Value: 2 } => -1,
                CilOperation.StoreArrayElementReference => -3,
                CilOperation.NewObject when operand is CilOperand.MethodInstance constructor =>
                    1 - constructor.Value.Signature.ParameterSignatureTypes.Length,
                _ => 0,
            };
            _maxStack = Math.Max(_maxStack, _stack);
            return offset;
        }

        public CilMethodBody Body(CilMethodBody original) => original with
        {
            MaxStack = _maxStack,
            Locals = [.. _locals.Select(local => local.StackKind)],
            LocalSignatureTypes = [.. _locals],
            ExceptionRegions = [],
            PinnedLocals = [],
            ArrayBoundsProof = null,
            IntegerCheckProof = null,
            Instructions = [.. _instructions],
        };
    }
}
