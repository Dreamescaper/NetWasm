// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Generic;
using System.Collections.Immutable;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

// The closed instantiations of the open generic registrations the program builds, each with the public instance
// constructors a container reflects over. Only a registered implementation is closed, over the closed service types
// the program asks for (its DI calls and reflected constructor parameters); not every constructed type it happens to
// use.
public interface IOpenGenericImplementationRoots
{
    IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Constructors)> Read(
        IEnumerable<CliTypeIdentity> serviceRequests,
        IEnumerable<CliTypeIdentity> reflectedTypes,
        IEnumerable<(CliTypeIdentity Service, CliTypeIdentity Implementation)> registrations,
        object scope);
}
