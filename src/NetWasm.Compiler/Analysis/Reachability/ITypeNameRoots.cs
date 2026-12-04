// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Generic;
using System.Collections.Immutable;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Analysis.Reachability;

// The types a reached Type.GetType names by constant string, each with the public instance constructors a caller that
// reflects over the result expects to find. A Type-valued annotation is not followed back to the values that reach it,
// so the constant name itself is the root.
public interface ITypeNameRoots
{
    IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Constructors)> Read(
        IEnumerable<CliTypeIdentity> types);
}
