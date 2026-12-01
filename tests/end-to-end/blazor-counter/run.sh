#!/usr/bin/env bash
# Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
# SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

set -euo pipefail

if [[ $# != 2 ]]; then
    echo "usage: run.sh <NetWasm 0.16.0 package directory> <Emscripten SDK directory>" >&2
    echo "The compiler, CoreLib and libraries come from this repository's Release build; the packages give the" >&2
    echo "host tools and reference facades." >&2
    exit 2
fi

package_root="$(cd "$1" && pwd)"
emsdk="$(cd "$2" && pwd)"
fixture="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$fixture/../../.." && pwd)"

# Accept either the NuGet global packages layout or separately unpacked packages.
package_path() {
    local path="$package_root/$1"
    if [[ -d "$path/0.16.0" ]]; then
        path="$path/0.16.0"
    fi
    if [[ ! -d "$path" ]]; then
        echo "missing package $1 0.16.0 in $package_root" >&2
        return 1
    fi
    printf '%s\n' "$path"
}

shared_framework() {
    local name="$1" framework
    framework="$(dotnet --list-runtimes | sed -n "s/^${name//./\\.} 11\\.0\\.0 \\[\(.*\)\\]$/\1\/11.0.0/p")"
    if [[ -z "$framework" ]]; then
        echo "$name 11.0.0 is required for this fixture" >&2
        return 1
    fi
    printf '%s\n' "$framework"
}

tools="$(package_path netwasm.hosttools.linux-x64)/tools/bin"
nwc="$repo/src/NetWasm.Compiler.Cli/bin/Release/net10.0/nwc.dll"
corelib="$repo/src/NetWasm.CoreLib/bin/Release/net10.0/NetWasm.CoreLib.dll"
framework="$(package_path netwasm.app.runtime)/framework"
for built in "$nwc" "$corelib"; do
    if [[ ! -f "$built" ]]; then
        echo "missing $built: build the repository in Release first" >&2
        exit 1
    fi
done
facades="$(package_path netwasm.app.ref)/ref/net10.0-netwasm"
aspnet="$(shared_framework Microsoft.AspNetCore.App)"
runtime="$(shared_framework Microsoft.NETCore.App)"
output="$(mktemp -d)"
trap 'rm -rf "$output"' EXIT

dotnet build "$fixture/Counter.csproj" -c Release
app="$fixture/bin/Release/net11.0/Counter.dll"
dotnet "$app"

compile=(dotnet "$nwc" -nologo -target:library -jsexportboundary+ -structureddiagnostics+
    -optimize:None "-wasmtools:$tools/wasm-tools" "-wit:$repo/wit/netwasm-platform-1.0.0"
    "-world:netwasm:platform@1.0.0/platform" -featureswitch:System.Resources.UseSystemResourceKeys=true
    "-out:$output/core.wasm" "-runtimelayout:$output/layout.json" "-interopmanifest:$output/interop.json"
    "-r:$corelib")
declare -A implementations
# A library this repository builds is taken from its build, which matches its CoreLib.
library() {
    local name="${1##*/}" built
    built="$repo/src/libraries/${name%.dll}/bin/Release/net10.0/$name"
    if [[ -f "$built" ]]; then printf '%s\n' "$built"; else printf '%s\n' "$1"; fi
}
for assembly in "$framework/"*.dll "$aspnet/Microsoft.AspNetCore.Components.dll" \
    "$aspnet/Microsoft.AspNetCore.Components.Web.dll" "$aspnet/Microsoft.AspNetCore.Metadata.dll" \
    "$aspnet/Microsoft.Extensions.DependencyInjection.dll" "$aspnet/Microsoft.JSInterop.dll" \
    "$runtime/Microsoft.Extensions.DependencyInjection.Abstractions.dll" \
    "$runtime/Microsoft.Extensions.Logging.Abstractions.dll"; do
    implementations["${assembly##*/}"]=1
    compile+=("-r:$(library "$assembly")")
done
for assembly in "$facades/"*.dll; do
    if [[ -z "${implementations[${assembly##*/}]:-}" ]]; then
        compile+=("-metadatareference:$assembly")
    fi
done
"${compile[@]}" "$app"

export PATH="$tools:$PATH"
export EMSDK_QUIET=1
source "$emsdk/emsdk_env.sh"
NETWASM_EMSDK_ROOT="$emsdk" "$repo/eng/build-netwasm-runtime.sh" \
    --runtime-layout "$output/layout.json" --output "$output/runtime.wasm"
"$emsdk/upstream/bin/wasm-merge" "$output/core.wasm" netwasm.application.v1 \
    "$output/runtime.wasm" netwasm.runtime.v1 --enable-exception-handling --enable-bulk-memory \
    --enable-multimemory --enable-nontrapping-float-to-int --enable-simd --enable-multivalue \
    -o "$output/counter.wasm"
"$tools/wasm-tools" validate "$output/counter.wasm" --features all
"$tools/node" "$fixture/run-browser.mjs" "$output/counter.wasm" "$output/interop.json"
