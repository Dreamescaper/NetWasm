// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Generic;
using System.Collections.Immutable;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

// The closed instantiations of the open generic definitions a registration closes at run time, each with the public
// instance constructors a container reflects over.
public interface IOpenGenericImplementationRoots
{
    IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Constructors)> Read(
        IEnumerable<EntityKey> openDefinitions, IEnumerable<CliTypeIdentity> usedTypes,
        IEnumerable<CliTypeIdentity> reflectedTypes, object scope);
}
