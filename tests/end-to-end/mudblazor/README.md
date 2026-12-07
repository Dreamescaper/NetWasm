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

The browser check:

1. loads `/` and waits for **“Hello, world!”** (screenshot `home.png`);
2. navigates directly to `/counter` (the MudBlazor drawer's nav link is outside Playwright's viewport), waits for
   **“Current count: 0”**, clicks **“Click me”** twice and waits for **“Current count: 2”** (screenshot `counter.png`);
3. fails on any page error or error-level console output.

## NetWasm features the fixture exercises

- **Route discovery** — `Router` finds the template's pages through `Assembly.ExportedTypes` + `[Route]`; the pages
  are named nowhere in code (`RouteTypeRoots`).
- **Type-value dataflow / render roots** — layouts and components named only by `typeof` in `BuildRenderTree` keep
  their constructors (`TypeValueFlowAnalyzer`, `ScanRenderTokens`).
- **Assembly and type attributes** — `Assembly.GetCustomAttributes`/`IsDefined` on run-time assemblies (the route
  attribute queries, `ResourceLocation`/`RootNamespace` localizers) are answered by a switch over the program's
  assemblies.
- **Erased logger** — the sample supplies `NetWasmLogger` as the non-generic logger `Logger<T>` is erased to.
- **`Type.GetType` roots** — the startup `Preserve` check keeps the closed JSON converter Blazor resolves by name.
- **Source-generated JSON** — `MudInteropJsonContext` supplies metadata for MudBlazor's JS interop DTOs, injected into
  the runtime's `JsonSerializerOptions` after the host is built.
- **Runtime delegate invoker** — `Delegate.DynamicInvoke` on a run-time delegate type (`Func<MouseEventArgs, Task>` from
  `EventCallbackWorkItem`) is answered by a switch over the program's delegate types, each through
  `DelegateMetadata.DynamicInvokeAny`.
- **Component-model free platform** — a raw core module gets no WASI 0.3 platform services; local time is UTC, hashing
  seeds from the runtime's `random_seed`, and component-only interfaces are not imported.

## Current sizes and times (Oz)

| Build | Time | Module |
|---|---|---|
| Managed compile + emit | ≈ 55 min (3316 s) | 32.0 MB before `wasm-opt` |
| `wasm-opt -Oz` | ≈ 34 min (2049 s) | — |
| Final merged application wasm | — | ≈ 16 MB (15.9 MB) |

Build times are dominated by the managed layout phase and the final `wasm-opt` run; the no-opt module is used because
the full closure's module is too large for an early optimizer pass to pay off.

## Fixture patches

- **`Program.cs`** — wraps host startup in `try`/`catch` that prints `NetWasm startup exception:` and `ex.ToString()`
  (the export boundary otherwise carries only the exception type id), and injects `MudInteropJsonContext` through
  `NetWasmTypeRoots.ConfigureJson`. Both live in `NetWasmLogger.cs` and are applied by `run.sh`.
- **`patch-bundle.py`** — applies this repository's raw-import-composer fix (a host without an interface binds the
  interface's resource helpers to failing functions) to the published `netwasm.runtime.*.mjs` chunk. It stays because
  the hosting **runtime chunk** is still produced by the `0.16.0` SDK/runtime package's composer; pointing
  `NetWasmHostingJavaScriptRoot` at this repository (as `run.sh` now does) replaces the hosting entry modules but not
  that chunk. Remove the patch when the SDK/runtime package used by the fixture is `0.16.1` or later.
- **`host/dotnet.netwasm.js`** — NetWasm's stand-in for .NET's `_framework/dotnet.js`, the part of `RuntimeAPI` that
  `blazor.webassembly.js` drives.
- **`serve-and-test.mjs`** — serves the site and drives Chromium (home, `/counter`, counter clicks, errors).

## Known gaps

- **`/weather`** — `HttpClientJsonExtensions.GetFromJsonAsync<WeatherForecast[]>` is a closed generic method the
  closed-world compiler does not instance (warning NW1016); the Weather page fails with a managed
  `MissingMethodException`. Routing and rendering of the page are otherwise fine.
- **WIT / `wasm-tools`** — component-model tests that select a WIT world still require the external `wasm-tools`
  binary; the fixture does not.
- **`JsonInteropMetadataCompilationTests`** — used to reach component-model imports through exception-message
  formatting; fixed by (1) guarding the timezone preflight on the component event loop, (2) seeding System.Text.Json's
  shared Marvin copy from the runtime's `random_seed`, and (3) selecting `WasiPlatform` only for a component or a
  JavaScript host, so a raw core module imports no component-model interfaces.
