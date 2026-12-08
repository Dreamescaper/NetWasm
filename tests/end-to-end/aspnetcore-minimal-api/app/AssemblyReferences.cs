// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Runtime.CompilerServices;

namespace MinimalApiApp;

// The Type.GetType roots resolve assembly-qualified names against the calling assembly's references.
// The app no longer uses every assembly in code, so name each assembly here to keep its reference in
// the app's metadata and let the compiler's name resolver find its types.
internal static class AssemblyReferences
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Touch()
    {
        _ = typeof(Microsoft.Extensions.Options.OptionsFactory<>);
        _ = typeof(Microsoft.Extensions.Logging.Logger<>);
        _ = typeof(Microsoft.Extensions.Logging.LoggerFilterOptions);
        _ = typeof(Microsoft.AspNetCore.Routing.RouteOptions);
        _ = typeof(Microsoft.Extensions.Diagnostics.Metrics.MetricsOptions);
    }
}
