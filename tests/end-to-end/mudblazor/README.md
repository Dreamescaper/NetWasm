# MudBlazor sample on NetWasm

Runs the MudBlazor WebAssembly template as a NetWasm **JsModule** inside Chromium, hosted by Blazor's own
`blazor.webassembly.js` through NetWasm's `_framework/dotnet.js`. The sample is built by the .NET SDK; its assemblies
are compiled by this repository's NetWasm compiler, and the fixture serves the published `wwwroot` beside the NetWasm
deployment.

## Versions

| Component | Version |
|---|---|
| MudBlazor template (`dotnet new mudblazorwasm`) | `MudBlazor.Templates::4.4.0` |
| MudBlazor package | `9.14.0` |
| Blazor WebAssembly | `Microsoft.AspNetCore.Components.WebAssembly` `11.0.0` (net11.0) |
| NetWasm | this repository (`0.16.1`) |
| Hosting project target | `net10.0-netwasm`, `OutputType=JsModule`, `NetWasmOptimization=Oz` |

## How to run

```bash
bash tests/end-to-end/mudblazor/run.sh <NetWasm 0.16.0 package directory> <Emscripten SDK directory>
```

`run.sh` creates the template under `$work/MudSample` (when missing), patches its `Program.cs` (see *Fixture patches*),
builds the sample with the SDK, publishes `tests/end-to-end/mudblazor/host` with this repository's compiler, assembles
a static site, and drives it in Chromium with `serve-and-test.mjs`.

`run.sh` needs this repository's Release builds of `NetWasm.Compiler.Cli`, `NetWasm.CoreLib`, the
`System.Text.Encodings.Web`/`System.Text.Json` libraries and `NetWasm.App.Ref`'s generated facades, plus the
repository's Playwright package.

## Profiles

- **Acceptance** — `run.sh` by default: `NetWasmOptimization=Oz` with the final `wasm-opt -Oz`, driven in **Chromium**.
  This is the acceptance run and the size/time baseline.
- **Development** — `run-dev.sh`: reuses `run.sh` with `MUDBLAZOR_OPTIMIZATION=None` (no final `wasm-opt`, the fastest
  compile) and `MUDBLAZOR_BROWSER=firefox`, because Chromium's Liftoff can abort on the large no-opt module. It runs
  the same Home/Counter/Weather checks. Both knobs also work directly:
  `MUDBLAZOR_OPTIMIZATION=O0 MUDBLAZOR_BROWSER=firefox bash run.sh`.

The browser check:

1. loads `/` and waits for **“Hello, world!”** (screenshot `home.png`);
2. navigates directly to `/counter` (the MudBlazor drawer's nav link is outside Playwright's viewport), waits for
   **“Current count: 0”**, clicks **“Click me”** twice and waits for **“Current count: 2”** (screenshot `counter.png`);
3. navigates directly to `/weather`, waits for **“Weather forecast”** and a forecast row served from
   `wwwroot/sample-data/weather.json`, and saves `weather.png`;
4. fails on any Home/Counter page error or error-level console output; Weather's remaining MudBlazor-internal console
   errors are printed for the next managed gap rather than failing the run.

## NetWasm features the fixture exercises

- **Route discovery** — `Router` finds the template's pages through `Assembly.ExportedTypes` + `[Route]`; the pages
  are named nowhere in code (`RouteTypeRoots`).
- **Type-value dataflow / render roots** — layouts and components named only by `typeof` in `BuildRenderTree` keep
  their constructors (`TypeValueFlowAnalyzer`, `ScanRenderTokens`).
- **Assembly and type attributes** — `Assembly.GetCustomAttributes`/`IsDefined` on run-time assemblies (the route
  attribute queries, `ResourceLocation`/`RootNamespace` localizers) are answered by a switch over the program's
  assemblies.
- **Closed generic service registrations** — dependency injection registers open services (`ILogger<>` ->
  `Logger<>`, `IOptions<>` -> `UnnamedOptionsManager<>`) and closes them with `MakeGenericType` for the service it
  resolves. The sample names those closed instantiations with constant `Type.GetType` calls in `Preserve`, so the
  compiler keeps them (with their public constructors) and the call resolves from the runtime type table.
- **`Type.GetType` roots** — the same startup check keeps Blazor's `DotNetObjectReference` JSON converter, which
  Blazor resolves by name.
- **Source-generated JSON** — `MudInteropJsonContext` supplies metadata for MudBlazor's JS interop DTOs, injected into
  the runtime's `JsonSerializerOptions` after the host is built.
- **Runtime delegate invoker** — `Delegate.DynamicInvoke` on a run-time delegate type (`Func<MouseEventArgs, Task>` from
  `EventCallbackWorkItem`) is answered by a switch over the program's delegate types, each through
  `DelegateMetadata.DynamicInvokeAny`.
- **Component-model free platform** — a raw core module gets no WASI 0.3 platform services; local time is UTC, hashing
  seeds from the runtime's `random_seed`, and component-only interfaces are not imported.

## Current sizes and times

| Build | Time | Module |
|---|---|---|
| Development: managed compile + emit (`None`) | ≈ 50 min (3010 s) | 33.2 MB, no `wasm-opt` |
| Acceptance: managed compile + emit (`Oz`) | ≈ 59 min (3538 s) | 34.1 MB before `wasm-opt` |
| Acceptance: `wasm-opt -Oz` | ≈ 36 min (2147 s) | — |
| Acceptance: final merged application wasm | — | ≈ 17 MB (16.96 MB) |

Build times are dominated by the managed layout phase and the final `wasm-opt` run. The previous build, which closed the
open generic registrations in the compiler and erased `Logger<T>` to a fixture stand-in, measured 3568 s + 2151.6 s and
a 16.91 MB final module; the fixture-side `Type.GetType` roots leave both essentially unchanged (33 named closed types,
−30 s managed compile, +0.05 MB final). The development profile skips the final optimizer, which is what the large
no-opt module needs.

## Fixture patches

- **`Program.cs`** — wraps host startup in `try`/`catch` that prints `NetWasm startup exception:` and `ex.ToString()`
  (the export boundary otherwise carries only the exception type id), and injects `MudInteropJsonContext` through
  `NetWasmTypeRoots.ConfigureJson`. Both live in `NetWasmTypeRoots.cs` and are applied by `run.sh`.
- **`patch-bundle.py`** — applies this repository's raw-import-composer fix (a host without an interface binds the
  interface's resource helpers to failing functions) to the published `netwasm.runtime.*.mjs` chunk. It stays because
  the hosting **runtime chunk** is still produced by the `0.16.0` SDK/runtime package's composer; pointing
  `NetWasmHostingJavaScriptRoot` at this repository (as `run.sh` now does) replaces the hosting entry modules but not
  that chunk. Remove the patch when the SDK/runtime package used by the fixture is `0.16.1` or later.
- **`host/dotnet.netwasm.js`** — NetWasm's stand-in for .NET's `_framework/dotnet.js`, the part of `RuntimeAPI` that
  `blazor.webassembly.js` drives.
- **`serve-and-test.mjs`** — serves the site and drives Chromium (home, `/counter`, counter clicks, errors).

## Known gaps

- **`/weather`** — the page renders through the fixture's source-generated `WeatherJsonContext`
  (`GetFromJsonAsync("sample-data/weather.json", WeatherJsonContext.Default.WeatherForecastArray)`). Reflection-based
  System.Text.Json without a source-generated context is what a fully trimmed/NativeAOT application does not support
  either, so the source generator is the app-side route, not a compiler feature. The table then logs MudBlazor-internal
  errors for `ParsableConverter<Int32>`/`<String>` (closed at run time), `MudPopover.MaxHeight`'s setter, and
  `KeyInterceptorOptions` interop metadata; those are the next managed gaps. Runtime generic instantiation for
  reference-type arguments remains a known NetWasm gap: NativeAOT shares canonical generic code, while NetWasm
  specializes every closed instantiation and defers canonical generic sharing.
- **WIT / `wasm-tools`** — component-model tests that select a WIT world still require the external `wasm-tools`
  binary; the fixture does not.
- **`JsonInteropMetadataCompilationTests`** — used to reach component-model imports through exception-message
  formatting; fixed by (1) guarding the timezone preflight on the component event loop, (2) seeding System.Text.Json's
  shared Marvin copy from the runtime's `random_seed`, and (3) using the component-model wall clock only where the
  Component Model's event loop or the JavaScript host binds it, so a raw core module imports no component-model
  interfaces.
