// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;

namespace NetWasm.Compiler.Core;

// A closed-world erasure: the closed instantiations of a generic definition the program cannot enumerate are
// replaced, in every identity the compiler builds, by one non-generic stand-in. The program supplies the stand-in, so
// a library whose dependency injection closes an open registration at run time (ILogger<> -> Logger<>) gets a type
// the compiler already compiled. The configuration is per compile; identity construction is static, so it is
// installed before any identity the compile keeps is built.
//
// The open definition itself stays: Microsoft.Extensions.DependencyInjection's ServiceDescriptor refuses a non-open
// implementation for an open service, and its container closes the registration with MakeGenericType. The definition
// is flagged as erased, and the runtime's MakeGenericType returns the stand-in instead of looking for a closed
// instantiation. Microsoft.Extensions.Logging.ILogger`1 is a marker interface any ILogger satisfies. The names live
// here, once.
public static class CliTypeErasures
{
    public const string ReplacementFullName = "NetWasm.Logging.NetWasmLogger";

    private const string LoggerFullName = "Microsoft.Extensions.Logging.Logger`1";
    private const string LoggerInterfaceFullName = "Microsoft.Extensions.Logging.ILogger`1";
    private const string LoggerBaseFullName = "Microsoft.Extensions.Logging.ILogger";

    private sealed record Configuration(
        ImmutableDictionary<string, CliTypeIdentity> Definitions,
        ImmutableDictionary<string, CliTypeIdentity> MarkerBases,
        ImmutableArray<CliTypeIdentity> RootedTypes)
    {
        public static Configuration Empty { get; } = new(
            ImmutableDictionary<string, CliTypeIdentity>.Empty,
            ImmutableDictionary<string, CliTypeIdentity>.Empty,
            []);
    }

    // The compile's configuration flows with its execution context: the compiler's worker tasks inherit it, and a
    // test process running compiles in parallel keeps each one's erasure to itself.
    private static readonly AsyncLocal<Configuration?> s_configuration = new();

    private static Configuration Current => s_configuration.Value ?? Configuration.Empty;

    // Installs the erasure the type definitions in this compile ask for: a compile whose input has no NetWasmLogger
    // erases nothing.
    public static void Configure(IEnumerable<TypeDefinitionModel> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        var byName = types
            .Where(type => type.DeclaringType is null)
            .GroupBy(type => type.FullName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        if (!byName.TryGetValue(ReplacementFullName, out var replacement) ||
            replacement.GenericArity != 0 ||
            !byName.TryGetValue(LoggerFullName, out var logger) ||
            logger.GenericArity != 1)
        {
            s_configuration.Value = Configuration.Empty;
            return;
        }

        var replacementIdentity = CliTypeIdentity.FromDefinition(replacement);
        var loggerIdentity = CliTypeIdentity.FromDefinition(logger);
        var definitions = ImmutableDictionary.CreateBuilder<string, CliTypeIdentity>(StringComparer.Ordinal);
        definitions.Add(LoggerFullName, replacementIdentity);
        var markers = ImmutableDictionary.CreateBuilder<string, CliTypeIdentity>(StringComparer.Ordinal);
        var rooted = ImmutableArray.CreateBuilder<CliTypeIdentity>();
        rooted.Add(replacementIdentity);
        // The open definition stays a Type object: a container registers the open service with it.
        rooted.Add(loggerIdentity);
        if (byName.TryGetValue(LoggerInterfaceFullName, out var markerInterface) &&
            markerInterface.GenericArity == 1 &&
            byName.TryGetValue(LoggerBaseFullName, out var markerBase) &&
            markerBase.GenericArity == 0)
        {
            var baseIdentity = CliTypeIdentity.FromDefinition(markerBase);
            markers.Add(LoggerInterfaceFullName, baseIdentity);
            // The runtime asks IsAssignableFrom against a closed ILogger<T>; its base must be registered for the
            // generated marker check to compare a candidate with it.
            rooted.Add(baseIdentity);
        }
        s_configuration.Value = new Configuration(
            definitions.ToImmutable(),
            markers.ToImmutable(),
            rooted.ToImmutable());
    }

    // The identities a compile must keep as Type objects: the stand-in, the erased open definition, and the marker
    // interface's base, from which a candidate's assignability to the marker is decided.
    public static ImmutableArray<CliTypeIdentity> RootedTypes =>
        Current.RootedTypes;

    // Whether a definition (or one of its closed instantiations) is erased to a stand-in this compile.
    public static bool IsErasedDefinition(CliTypeIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var definitions = Current.Definitions;
        if (identity.FullName is { } fullName && definitions.ContainsKey(fullName))
        {
            return true;
        }
        return identity.Shape == CliTypeShape.GenericInstantiation &&
            identity.ElementType is { } definition &&
            IsErasedDefinition(definition);
    }

    // The stand-in a closed instantiation of an erased definition becomes, or the stand-in of the open definition a
    // runtime MakeGenericType is asked to close. The stand-in itself is returned unchanged.
    public static bool TryGetErasedTarget(CliTypeIdentity identity, out CliTypeIdentity replacement)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var definitions = Current.Definitions;
        if (identity.FullName is { } fullName && definitions.TryGetValue(fullName, out replacement!))
        {
            return true;
        }
        if (identity.Shape == CliTypeShape.GenericInstantiation &&
            identity.ElementType is { } definition &&
            TryGetErasedTarget(definition, out replacement))
        {
            return true;
        }
        replacement = null!;
        return false;
    }

    // The base interface whose implementations satisfy the marker interface, for ILogger<T> (open or closed) this
    // compile marks.
    public static bool TryGetMarkerBase(CliTypeIdentity identity, out CliTypeIdentity markerBase)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var markers = Current.MarkerBases;
        if (identity.FullName is { } fullName && markers.TryGetValue(fullName, out markerBase!))
        {
            return true;
        }
        if (identity.Shape == CliTypeShape.GenericInstantiation &&
            identity.ElementType?.FullName is { } definition &&
            markers.TryGetValue(definition, out markerBase!))
        {
            return true;
        }
        markerBase = null!;
        return false;
    }
}
