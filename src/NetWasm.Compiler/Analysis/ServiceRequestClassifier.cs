// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis;

// The types a run-time container may be asked to close an open generic registration over. A closed-world compiler
// cannot enumerate them, so it keeps the ones the program's DI code names as service types: a GetRequiredService<T>,
// or the service type of an Add/TryAdd/Configure registration. Constructor parameter types of reflected or constructed
// types add the rest (OpenGenericImplementationRoots reads those), as DI resolves a constructor's parameters as
// services.
internal static class ServiceRequestClassifier
{
    private const string DependencyInjection = "Microsoft.Extensions.DependencyInjection";
    private const string Options = "Microsoft.Extensions.Options";

    public static IEnumerable<CliTypeIdentity> ServiceTypes(MethodInstanceModel method)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (method.MethodArguments.IsDefaultOrEmpty)
        {
            yield break;
        }
        var declaring = method.DeclaringType.FullName ?? "";
        var name = method.Definition.Name;
        // A container resolves a service the program asks for by its type argument.
        if ((declaring == DependencyInjection + ".ServiceProviderServiceExtensions" ||
             declaring == DependencyInjection + ".ServiceProviderKeyedServiceExtensions") &&
            name is "GetService" or "GetRequiredService" or "GetKeyedService" or "GetRequiredKeyedService")
        {
            foreach (var argument in method.MethodArguments)
            {
                yield return argument;
            }
            yield break;
        }
        // A registration names its service as the first type argument (AddSingleton<TService, TImplementation>), and
        // an AddOptions/Configure call names the options type, whose IOptions<T>/IOptionsMonitor<T> the program then
        // asks for.
        if ((declaring.StartsWith(DependencyInjection + ".", StringComparison.Ordinal) ||
             declaring.StartsWith(Options + ".", StringComparison.Ordinal)) &&
            (name.StartsWith("Add", StringComparison.Ordinal) ||
             name.StartsWith("TryAdd", StringComparison.Ordinal) ||
             name.StartsWith("Replace", StringComparison.Ordinal) ||
             name.StartsWith("Configure", StringComparison.Ordinal) ||
             name.StartsWith("PostConfigure", StringComparison.Ordinal)))
        {
            yield return method.MethodArguments[0];
        }
    }

    // An open registration's (service, implementation) pair, as the program builds it: a generic Add*/TryAdd* call's
    // type arguments, or a ServiceDescriptor construction whose two Type operands are materialized typeofs. A pair is
    // recorded for every registration; the closure closes only the open ones over the closed services the program asks
    // for.
    public static IEnumerable<(CliTypeIdentity Service, CliTypeIdentity Implementation)> Registrations(
        MethodInstanceModel method, ImmutableArray<CilInstruction> instructions, int callIndex,
        ITypeIdentityResolver identities)
    {
        ArgumentNullException.ThrowIfNull(method);
        var declaring = method.DeclaringType.FullName ?? "";
        var name = method.Definition.Name;
        if (declaring == DependencyInjection + ".ServiceDescriptor")
        {
            if (method.MethodArguments.Length >= 2)
            {
                yield return (method.MethodArguments[0], method.MethodArguments[1]);
                yield break;
            }
            if (MaterializedPair(instructions, callIndex, identities) is { } pair)
            {
                yield return pair;
            }
            yield break;
        }
        if (declaring == DependencyInjection + ".ServiceCollectionServiceExtensions" &&
            name is "AddSingleton" or "TryAddSingleton" or "AddScoped" or "TryAddScoped" or
                "AddTransient" or "TryAddTransient")
        {
            if (method.MethodArguments.Length >= 2)
            {
                yield return (method.MethodArguments[0], method.MethodArguments[1]);
            }
            else if (method.MethodArguments.Length == 1)
            {
                // AddSingleton<TService>(IServiceCollection) registers the service as its own implementation.
                yield return (method.MethodArguments[0], method.MethodArguments[0]);
            }
        }
    }

    // The two Type values a ServiceDescriptor constructor or factory was passed, in service/implementation order. The
    // immediates are the typeof materializations just before the call; a computed Type operand is skipped.
    private static (CliTypeIdentity Service, CliTypeIdentity Implementation)? MaterializedPair(
        ImmutableArray<CilInstruction> instructions, int callIndex, ITypeIdentityResolver identities)
    {
        var found = new List<CliTypeIdentity>(2);
        for (var index = callIndex - 1; index >= 0 && found.Count < 2; index--)
        {
            var instruction = instructions[index];
            if (instruction.Operation is CilOperation.Call or CilOperation.CallVirtual or CilOperation.NewObject)
            {
                break;
            }
            if (instruction.Operation == CilOperation.MaterializeType)
            {
                switch (instruction.Operand)
                {
                    case CilOperand.TypeIdentity type:
                        found.Add(type.Value);
                        break;
                    case CilOperand.Entity entity:
                        found.Add(identities.GetTypeIdentity(entity.Key));
                        break;
                }
            }
        }
        return found.Count == 2 ? (found[1], found[0]) : null;
    }
}
