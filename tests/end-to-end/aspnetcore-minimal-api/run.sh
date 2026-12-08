#!/usr/bin/env bash
# Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
# SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0
#
# Builds a small ASP.NET Core app, compiles it and the ASP.NET Core shared framework with NetWasm into
# one wasi:http service component, serves it with wasmtime, and checks the endpoints.
set -euo pipefail

fixture="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$fixture/../../.." && pwd)"
work="${ASPNETCORE_MINIMAL_API_WORK:-$(mktemp -d)}"
port="${PORT:-8090}"
wasmtime="${WASMTIME:-$(command -v wasmtime || true)}"

if [[ -z "$wasmtime" || ! -x "$wasmtime" ]]; then
    echo "wasmtime is required: set WASMTIME to its path, or install it from https://wasmtime.dev" >&2
    exit 1
fi
if [[ ! -f "$repo/src/NetWasm.Compiler.Cli/bin/Release/net10.0/nwc.dll" ]]; then
    echo "Build the repository's Release compiler and runtime first: nwc, CoreLib and NetWasm.App.Ref." >&2
    exit 1
fi

runtime_dir() {
    local name="$1" line version directory
    line="$(dotnet --list-runtimes | awk -v n="$name" \
        '$1 == n && $2 ~ /^11\./ && $2 !~ /-/ { print }' | sort -V | tail -1)"
    if [[ -z "$line" ]]; then
        return 1
    fi
    version="$(awk '{ print $2 }' <<<"$line")"
    directory="$(sed -E 's/.*\[(.*)\]/\1/' <<<"$line")"
    printf '%s/%s' "$directory" "$version"
}

aspnetcore="$(runtime_dir Microsoft.AspNetCore.App)" || {
    echo "Microsoft.AspNetCore.App 11.x is required." >&2
    exit 1
}
netcore="$(runtime_dir Microsoft.NETCore.App)" || {
    echo "Microsoft.NETCore.App 11.x is required." >&2
    exit 1
}

echo "work directory: $work"
echo "ASP.NET Core: $aspnetcore"
echo "runtime:      $netcore"

dotnet publish "$fixture/app/MinimalApiApp.csproj" -c Release -o "$work/app"

cat > "$work/nwc" <<NWC
#!/usr/bin/env bash
exec "$(command -v dotnet)" "$repo/src/NetWasm.Compiler.Cli/bin/Release/net10.0/nwc.dll" "\$@"
NWC
chmod +x "$work/nwc"

dotnet publish "$fixture/host/MinimalApiHost.csproj" -c Release -o "$work/host" \
    -p:MinimalApiAppBin="$work/app" \
    -p:AspNetCoreSharedFramework="$aspnetcore" \
    -p:DotNetCoreSharedFramework="$netcore" \
    -p:NetWasmRepository="$repo/" \
    -p:NetWasmCompilerPath="$work/nwc"

server_log="$work/wasmtime.log"
"$wasmtime" serve -Sp3 -Scli --addr "127.0.0.1:$port" "$work/host/MinimalApiHost.wasm" >"$server_log" 2>&1 &
server="$!"
trap 'kill "$server" 2>/dev/null || true; wait "$server" 2>/dev/null || true' EXIT

ready=false
for _ in $(seq 1 120); do
    if curl -fsS --max-time 2 "http://127.0.0.1:$port/" >/dev/null 2>&1; then
        ready=true
        break
    fi
    sleep 1
done
if [[ "$ready" != true ]]; then
    echo "wasmtime did not start; log follows:" >&2
    cat "$server_log" >&2
    exit 1
fi

check() {
    local path="$1" expected="$2" body
    body="$(curl -fsS --max-time 30 "http://127.0.0.1:$port$path")"
    if [[ "$body" != *"$expected"* ]]; then
        echo "FAIL $path: expected to contain '$expected'" >&2
        echo "$body" >&2
        exit 1
    fi
    echo "ok $path"
}

check / "Hello from ASP.NET Core Minimal API on NetWasm"
check /weatherforecast '"TemperatureC"'
check /openapi/v1.json '"openapi": "3.1.0"'
check /docs "api-reference"
status="$(curl -sS -o /dev/null -w '%{http_code}' --max-time 30 "http://127.0.0.1:$port/missing")"
if [[ "$status" != 404 ]]; then
    echo "FAIL /missing: expected 404, got $status" >&2
    exit 1
fi
echo "ok /missing (404)"
echo "module: $(stat -c '%s bytes' "$work/host/MinimalApiHost.wasm")"
