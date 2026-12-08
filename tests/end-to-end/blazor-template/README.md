# Stock Blazor WebAssembly template on NetWasm

Live demo: <https://dreamescaper.github.io/NetWasm/>

Runs the stock `dotnet new blazorwasm` template as a NetWasm **JsModule** inside a browser, hosted by Blazor's own
`blazor.webassembly.js` through NetWasm's `_framework/dotnet.js`. The sample is built by the .NET SDK; its assemblies
are compiled by this repository's NetWasm compiler, and the fixture serves the published `wwwroot` beside the NetWasm
deployment.

This is the smaller acceptance target for the reflection work: no MudBlazor, no auth, just the template's Home,
Counter and Weather pages.

## Versions

| Component | Version |
|---|---|
| Template (`dotnet new blazorwasm`) | the installed .NET SDK's template, retargeted to `net11.0` |
| Blazor WebAssembly | `Microsoft.AspNetCore.Components.WebAssembly` `11.0.0` |
| NetWasm | this repository (`0.16.1`) |
| Hosting project target | `net10.0-netwasm`, `OutputType=JsModule`, `NetWasmOptimization=Oz` |

## How to run

```bash
bash tests/end-to-end/blazor-template/run.sh
```

`run.sh` creates `$work/BlazorSample` with `dotnet new blazorwasm` (when missing), retargets it to `net11.0`, applies
the fixture patches below, builds it with the SDK, publishes `tests/end-to-end/blazor-template/host` with this
repository's compiler, assembles a static site, and drives it in Chromium with `serve-and-test.mjs`.

It needs this repository's Release builds of `NetWasm.Compiler.Cli`, `NetWasm.CoreLib`, the
`System.Text.Encodings.Web`/`System.Text.Json` libraries and `NetWasm.App.Ref`'s generated facades, plus the
repository's Playwright package.

## Profiles

- **Acceptance** — `run.sh` by default: `NetWasmOptimization=Oz` with the final `wasm-opt -Oz`, driven in **Chromium**.
- **Development** — `run-dev.sh`: reuses `run.sh` with `BLAZOR_TEMPLATE_OPTIMIZATION=None` (no final `wasm-opt`, the
  fastest compile) and `BLAZOR_TEMPLATE_BROWSER=firefox`, because Chromium's Liftoff can abort on the large no-opt
  module. Both knobs also work directly:
  `BLAZOR_TEMPLATE_OPTIMIZATION=O0 BLAZOR_TEMPLATE_BROWSER=firefox bash run.sh`.

## The browser check

1. loads `/` and waits for **“Hello, world!”** (screenshot `home.png`);
2. navigates directly to `/counter`, waits for **“Current count: 0”**, clicks **“Click me”** twice and waits for
   **“Current count: 2”** (screenshot `counter.png`);
3. navigates directly to `/weather`, waits for **“Weather forecast”** and a forecast row served from
   `wwwroot/sample-data/weather.json` (screenshot `weather.png`);
4. fails on any Home/Counter page error or error-level console output; Weather's remaining console errors are printed
   for the next managed gap rather than failing the run.

## Current sizes and times

| Build | Time | Module |
|---|---|---|
| Development: managed compile + emit (`None`, Firefox) | 458 s | 18.90 MB core, 14.30 MB final (no `wasm-opt`) |
| Acceptance: managed compile + emit (`Oz`) | 627 s | 15.0 MB before `wasm-opt` |
| Acceptance: `wasm-opt -Oz` | 159 s | — |
| Acceptance: final module (Chromium) | — | 7.33 MB |

Both profiles pass Home, Counter and Weather. The Weather page renders from the source-generated context with no
console errors on the stock template.

The shared runtime delegate invoker is included. Against the specialization-only baseline it trades +26 s of managed
compile for a 0.33 MB smaller final module (7.66 -> 7.33 MB) and a much shorter `wasm-opt` run (1503 -> 159 s); the
total acceptance cycle drops from ~2105 s to ~786 s.

## Fixture patches

- **`NetWasmTypeRoots.cs`** — the closed `Logger<T>`/options types the template's dependency injection closes at run
  time. NetWasm's compiler no longer closes open registrations itself; the sample names the closed types with constant
  `Type.GetType` calls, and `Preserve` keeps them (with their public constructors). The list starts from the Blazor
  subset of the MudBlazor fixture and is extended from runtime errors. See
  [`../mudblazor/type-roots.md`](../mudblazor/type-roots.md) for how to find and maintain it.
- **`WeatherJson.cs`** — the `WeatherForecast` DTO moved out of `Pages/Weather.razor`, plus a source-generated
  `WeatherJsonContext` for `WeatherForecast[]` (Default generation, camelCase, case-insensitive). `run.sh` patches the
  page to `GetFromJsonAsync("sample-data/weather.json", WeatherJsonContext.Default.WeatherForecastArray)`; this is the
  app-side route a trimmed/NativeAOT application uses instead of reflection-based JSON.
- **`Program.cs`** — wraps host startup in `try`/`catch` that prints `NetWasm startup exception:` and `ex.ToString()`
  (the export boundary otherwise carries only the exception type id).
- **`patch-bundle.py`** — applies this repository's raw-import-composer fix to the published
  `netwasm.runtime.*.mjs` chunk. It stays while the hosting runtime chunk is produced by the `0.16.0` SDK/runtime
  package's composer; pointing `NetWasmHostingJavaScriptRoot` at this repository replaces the hosting entry modules
  but not that chunk. Remove the patch when the fixture's SDK/runtime package is `0.16.1` or later.
- **`host/dotnet.netwasm.js`** — NetWasm's stand-in for .NET's `_framework/dotnet.js`, the part of `RuntimeAPI` that
  `blazor.webassembly.js` drives.
- **`serve-and-test.mjs`** — serves the site and drives the browser (home, `/counter`, counter clicks, `/weather`,
  errors).

## Known gaps

- **Weather's JSON context** — the page uses the source-generated `WeatherJsonContext`, not reflection-based
  `GetFromJsonAsync<T>`. Fully trimmed/NativeAOT applications do not support the reflection path either, so this is
  the app-side route, not a compiler feature.
- **Runtime generic instantiation** — NetWasm specializes every closed instantiation and has no canonical generic
  sharing yet; the `Type.GetType` list supplies the closed service types DI would otherwise close at run time. NativeAOT
  shares canonical generic code and can create reference-type instantiations at run time; NetWasm's canonical sharing is
  deferred.
