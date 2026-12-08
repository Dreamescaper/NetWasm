#!/usr/bin/env bash
# Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
# SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0
#
# Runs the stock Blazor WebAssembly template (`dotnet new blazorwasm`) on NetWasm in Chromium, with Blazor's own
# blazor.webassembly.js: the template (retargeted to net11.0 for Blazor's out-of-process renderer) is built by the
# .NET SDK, its assemblies are compiled by this repository's NetWasm compiler into a JsModule, and NetWasm's dotnet.js
# in _framework hosts it for Blazor.
#
# Needs this repository's Release builds of NetWasm.Compiler.Cli (net10.0), NetWasm.CoreLib,
# src/libraries/System.Text.Encodings.Web and NetWasm.App.Ref's facades (its NetWasmAppRefGenerateFrameworkFacades
# target), network access for NuGet, and the repository's npm packages (Playwright).
set -euo pipefail

fixture="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$fixture/../../.." && pwd)"
work="${BLAZOR_TEMPLATE_WORK:-$(mktemp -d)}"
# The acceptance run is Oz + Chromium; run-dev.sh selects None + Firefox through these.
optimization="${BLAZOR_TEMPLATE_OPTIMIZATION:-}"
browser="${BLAZOR_TEMPLATE_BROWSER:-chromium}"
mkdir -p "$work"
echo "work directory: $work (optimization: ${optimization:-Oz}, browser: $browser)"

# 1. The stock Blazor WebAssembly template on net11.0. No auth, no MudBlazor.
if [[ ! -f "$work/BlazorSample/BlazorSample.csproj" ]]; then
    dotnet new blazorwasm -n BlazorSample -o "$work/BlazorSample" --no-restore
    sed -i 's|<TargetFramework>net10.0</TargetFramework>|<TargetFramework>net11.0</TargetFramework>|; s|Version="10.\*"|Version="11.0.0"|g' \
        "$work/BlazorSample/BlazorSample.csproj"
fi
# The app-side Type.GetType roots for the open logger/options registrations DI closes at run time.
cp "$fixture/NetWasmTypeRoots.cs" "$work/BlazorSample/NetWasmTypeRoots.cs"
# The Weather page fetches through a source-generated JsonTypeInfo, as a trimmed/NativeAOT app must. The DTO moves
# out of the Razor @code so the source generator can see it.
cp "$fixture/WeatherJson.cs" "$work/BlazorSample/WeatherJson.cs"
python3 - "$work/BlazorSample/Pages/Weather.razor" <<'PY'
import sys
from pathlib import Path
page = Path(sys.argv[1])
text = page.read_text()
if 'GetFromJsonAsync<WeatherForecast[]>("sample-data/weather.json")' in text:
    text = text.replace(
        'forecasts = await Http.GetFromJsonAsync<WeatherForecast[]>("sample-data/weather.json");',
        'forecasts = await Http.GetFromJsonAsync("sample-data/weather.json", '
        'WeatherJsonContext.Default.WeatherForecastArray);')
text = text.replace("<h1>Weather</h1>", "<h1>Weather forecast</h1>")
if "public class WeatherForecast" in text:
    start = text.index("    public class WeatherForecast")
    end = text.index("\n    }\n", start) + len("\n    }\n")
    page.write_text(text[:start] + text[end:])
else:
    page.write_text(text)
PY
# The host's startup runs inside a catch that reports the managed exception before it crosses the export boundary,
# where only its type id would remain.
python3 - "$work/BlazorSample/Program.cs" <<'PY'
import sys
from pathlib import Path
program = Path(sys.argv[1])
text = program.read_text()
if "NetWasm startup exception:" not in text:
    marker = "var builder = WebAssemblyHostBuilder.CreateDefault(args);"
    run = "await builder.Build().RunAsync();"
    block_start = text.index(marker)
    block_end = text.rindex(run) + len(run)
    inner = "\n".join("    " + line if line.strip() else line
                       for line in text[block_start:block_end].splitlines())
    text = (text[:block_start]
            + "try\n{\n" + inner
            + "\n}\ncatch (Exception exception)\n{\n"
            + "    Console.Error.WriteLine(\"NetWasm startup exception:\");\n"
            + "    Console.Error.WriteLine(exception.ToString());\n"
            + "    throw;\n}"
            + text[block_end:])
    program.write_text(text)
PY
dotnet publish "$work/BlazorSample/BlazorSample.csproj" -c Release -o "$work/BlazorSample/publish"

# 2. The template's assemblies as a NetWasm JsModule, compiled by this repository's nwc.
rm -rf "$work/host"
cp -r "$fixture/host" "$work/host"
cat > "$work/host/nwc" <<NWC
#!/usr/bin/env bash
exec "$(command -v dotnet)" "$repo/src/NetWasm.Compiler.Cli/bin/Release/net10.0/nwc.dll" "\$@"
NWC
chmod +x "$work/host/nwc"
publish_arguments=()
if [[ -n "$optimization" ]]; then
    publish_arguments+=("-p:NetWasmOptimization=$optimization")
fi
dotnet publish "$work/host/BlazorSample.NetWasm.csproj" -c Release -o "$work/host/publish" \
    "-p:BlazorSampleBin=$work/BlazorSample/bin/Release/net11.0" "-p:NetWasmRepository=$repo/" \
    "-p:NetWasmCompilerPath=$work/host/nwc" \
    "-p:NetWasmHostingJavaScriptRoot=$repo/src/NetWasm.Hosting/JavaScript" \
    "${publish_arguments[@]}"
python3 "$fixture/patch-bundle.py" "$work/host/publish/browser"

# 3. The site: the template's published wwwroot, the NetWasm deployment, and NetWasm's dotnet.js.
site="$work/site"
rm -rf "$site"
cp -r "$work/BlazorSample/publish/wwwroot" "$site"
rm -f "$site"/_framework/dotnet.*.js* "$site"/_framework/*.wasm* "$site"/_framework/icudt* \
    "$site"/index.html.br "$site"/index.html.gz
cp -r "$work/host/publish/browser" "$site/browser"
cp "$fixture/host/dotnet.netwasm.js" "$site/_framework/dotnet.js"
# Blazor imports ./_framework/dotnet.js through the page's import map, with the .NET runtime's integrity.
python3 - "$site/index.html" <<'PY'
import re, sys
from pathlib import Path
page = Path(sys.argv[1])
html = re.sub(r'<script type="importmap">.*?</script>', '', page.read_text(), flags=re.S)
page.write_text(re.sub(r'\s*<link href="_framework/dotnet\.[^"]*" rel="preload"[^>]*/>', '', html))
PY

# 4. The browser check: Home, Counter and Weather (Chromium for acceptance, Firefox for run-dev.sh).
mkdir -p "$work/screenshots"
BLAZOR_TEMPLATE_BROWSER="$browser" node "$fixture/serve-and-test.mjs" "$site" "$work/screenshots"
