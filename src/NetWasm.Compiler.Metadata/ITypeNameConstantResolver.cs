// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using NetWasm.Compiler.Core;

namespace NetWasm.Compiler.Metadata;

// Resolves the constant string a Type.GetType call names at run time, using the same serialized type-name reader
// custom attributes use: assembly-qualified names, nested types, arrays and closed generics, with the calling
// assembly for unqualified names and CoreLib as the fallback. Accessibility does not filter the lookup, as a string
// bypasses C#'s rules.
internal interface ITypeNameConstantResolver
{
    CliTypeIdentity? Resolve(string name, AssemblyIdentity sourceAssembly);
}
