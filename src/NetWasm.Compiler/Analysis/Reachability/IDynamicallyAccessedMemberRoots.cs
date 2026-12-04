// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Generic;
using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Analysis.Reachability;

// The members a reachable method names through its trimming annotations, as one accessor of each property a
// descriptor planner extends to the property and both its accessors.
public interface IDynamicallyAccessedMemberRoots
{
    IEnumerable<MethodInstanceModel> Read(MethodInstanceModel method);
}
