// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using NetWasm.Compiler.Analysis.Attributes;
using NetWasm.Compiler.Analysis.Constants;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Analysis.Reachability;

// Builder: Type.GetProperties finds the properties the program keeps through two CoreLib tables in
// System.Reflection.RuntimeTypeMembers, whose bodies this writes once the program reaches them:
//
//     MethodBase[] DeclaredPropertyAccessors(Type type)
//         if (type == typeof(A)) return [get_X, set_Y, ...];   // one accessor of each kept property A declares
//         ...
//         return [];
//
//     Attribute[]? DeclaredPropertyAttributes(MethodBase accessor)
//         if (accessor == get_X) return [new ParameterAttribute(), ...];   // X's own attributes, newly built
//         ...
//         return [];
//
// A property's key accessor is its getter, or its setter when it has none, in both tables. An attribute that cannot be
// built here makes its property's entry null, which CoreLib reports when the program queries it. The kept properties are
// the closure's (PropertyDescriptors), which grows with the program, so each round writes a table again when the set has
// changed. The accessors' descriptors are already kept; the attribute constructors this names are reached from the body.
internal sealed class RuntimeTypeMemberTableReducer(PropertyAttributeConstructions? attributes) : IReachableProgramReducer
{
    private const string OwnerType = "System.Reflection.RuntimeTypeMembers";
    private const string AccessorTable = "DeclaredPropertyAccessors";
    private const string AttributeTable = "DeclaredPropertyAttributes";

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
                body.Method.Definition.Name is AccessorTable or AttributeTable)
            .ToArray();
        if (tables.Length == 0)
        {
            return ImmutableDictionary<string, CilMethodBody>.Empty;
        }
        var properties = program.PropertyDescriptors.Values
            .Where(property => (property.Getter ?? property.Setter) is not null)
            .OrderBy(property => property.CanonicalName, StringComparer.Ordinal)
            .ToImmutableArray();
        var result = ImmutableDictionary.CreateBuilder<string, CilMethodBody>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            var name = table.Method.CanonicalName;
            var key = string.Join(";", properties.Select(property => property.CanonicalName));
            if (properties.IsEmpty || _written.GetValueOrDefault(name) == key && (Carries(table.Body) || _empty.Contains(name)))
            {
                continue;
            }
            var element = table.Method.Signature.ReturnSignatureType.ElementType ??
                throw new InvalidOperationException($"{OwnerType}.{table.Method.Definition.Name} must return an array.");
            var writer = new TableWriter(element);
            if (table.Method.Definition.Name == AccessorTable)
            {
                WriteAccessors(writer, properties);
            }
            else if (attributes is not null)
            {
                WriteAttributes(writer, properties, attributes);
            }
            else
            {
                continue;
            }
            _written[name] = key;
            // A table without cases is CoreLib's own body, an empty array for every argument.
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

    private static void WriteAccessors(TableWriter writer, ImmutableArray<PropertyInstanceModel> properties)
    {
        foreach (var group in properties.GroupBy(property => property.DeclaringType)
            .OrderBy(group => group.Key.CanonicalName, StringComparer.Ordinal))
        {
            writer.Case(
                () =>
                {
                    writer.Emit(CilOperation.LoadTypeToken, new CilOperand.TypeIdentity(group.Key));
                    writer.Emit(CilOperation.MaterializeType, new CilOperand.TypeIdentity(group.Key));
                },
                () => writer.Array([.. group.Select(property => (Action)(() => writer.Accessor(Key(property))))]));
        }
        writer.Otherwise(() => writer.Array([]));
    }

    private static void WriteAttributes(TableWriter writer, ImmutableArray<PropertyInstanceModel> properties,
        PropertyAttributeConstructions attributes)
    {
        foreach (var property in properties)
        {
            var plans = attributes.Plan(property);
            if (plans is { IsEmpty: true })
            {
                continue;
            }
            writer.Case(
                () => writer.Accessor(Key(property)),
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
        writer.Otherwise(() => writer.Array([]));
    }

    // The accessor both tables key a property by.
    private static MethodInstanceModel Key(PropertyInstanceModel property) => (property.Getter ?? property.Setter)!;

    // Whether the program's body is one this wrote: every case reads the argument, which CoreLib's bodies do not.
    private static bool Carries(CilMethodBody body) =>
        body.Instructions.Any(instruction => instruction.Operation == CilOperation.LoadArgument);

    // Writes a body of cases comparing argument 0 with a reference each case pushes, each returning its value.
    private sealed class TableWriter(CliTypeIdentity element)
    {
        private readonly List<CilInstruction> _instructions = [];
        private readonly List<CliTypeIdentity> _locals = [];
        private int _maxStack = 2;
        private int _stack;

        public int NextLocal => _locals.Count;

        public int Cases { get; private set; }

        public void Case(Action key, Action value)
        {
            Cases++;
            Emit(CilOperation.LoadArgument, new CilOperand.Index(0));
            key();
            Emit(CilOperation.CompareEqual, new CilOperand.None());
            var toNext = Emit(CilOperation.BranchIfFalse, new CilOperand.BranchTarget(0));
            value();
            Emit(CilOperation.Return, new CilOperand.None());
            _instructions[toNext] = _instructions[toNext] with { Operand = new CilOperand.BranchTarget(_instructions.Count) };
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

        // The accessor's MethodBase, as MethodBase.GetMethodFromHandle(handle[, declaringType]) gives it.
        public void Accessor(MethodInstanceModel accessor)
        {
            Emit(CilOperation.LoadMethodToken, new CilOperand.MethodInstance(accessor));
            var generic = accessor.DeclaringType.Shape == CliTypeShape.GenericInstantiation;
            if (generic)
            {
                Emit(CilOperation.LoadTypeToken, new CilOperand.TypeIdentity(accessor.DeclaringType));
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
                    CilOperation.LoadInt32 or CilOperation.LoadNull or CilOperation.Duplicate => 1,
                CilOperation.CompareEqual or CilOperation.BranchIfFalse or CilOperation.Return => -1,
                CilOperation.MaterializeMethod when operand is CilOperand.Index { Value: 2 } => -1,
                CilOperation.StoreArrayElementReference => -3,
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
