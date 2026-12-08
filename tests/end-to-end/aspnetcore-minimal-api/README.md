# ASP.NET Core on NetWasm over `wasi:http`

A proof of concept that runs an ASP.NET Core request pipeline as a NetWasm **`wasi:http` service
component**. It answers `/`, `/weatherforecast`, `/openapi/v1.json` and `/docs` under `wasmtime serve`.

This is the first step towards the stock ASP.NET Core Minimal API model, not a finished one. The
blocker is described below: standard endpoint routing (`MapGet`, `UseRouting`, `UseMiddleware`)
creates middleware through `ActivatorUtilities`' expression factory, which needs reflection
delegate creation that NetWasm does not provide yet. The fixture therefore composes an
`ApplicationBuilder` pipeline and routes the two paths by hand, while keeping the ASP.NET Core
`HttpContext`, feature collection, DI and `System.Text.Json` source-generation contracts.

## What works

| Part | Status |
|---|---|
| ASP.NET Core shared framework compiled by NetWasm | yes, the minimal routing/HTTP/DI/logging/options closure |
| `ApplicationBuilder` + `HttpContext` + request/response features | yes |
| Dependency injection, options and logging | yes, with the closed `Type.GetType` roots below |
| Source-generated JSON (`JsonSerializerContext`) | yes; `/weatherforecast` returns the template's five-day array |
| `wasi:http` transport | yes; `WasiHttpServer` maps the WIT request to `HttpContext` features and back |
| OpenAPI document | a hand-written 3.1 document at `/openapi/v1.json`, with Scalar at `/docs` |
| Standard `MapGet` / `UseRouting` / `UseEndpoints` | blocked, see below |

The component is **6.0 MB** (Release, `NetWasmOptimization=None`). The build compiles the app and the
ASP.NET Core shared framework into the one component; no Kestrel, sockets or TLS is involved.

## Layout

- `app/` — an ordinary `net11.0` ASP.NET Core app. `WasmHosting` builds the pipeline once and
  `WasiHttpServer` turns each `wasi:http` call into an `HttpContext` request.
- `host/` — a NetWasm `Component` with `NetWasmWorld=service`. Its `ServiceExports.Handle` forwards
  to the app's `WasmHosting.Handle` through `UnsafeAccessor`; the host compile includes the app's
  assemblies and the ASP.NET Core shared framework.
- `app/NetWasmTypeRoots.cs` — the closed `Logger<T>` and
  `IOptions`/`OptionsFactory`/`OptionsMonitor`/`OptionsCache` types DI closes at run time, named with
  constant `Type.GetType` calls, as the Blazor fixture does.

## Run

```bash
WASMTIME=/path/to/wasmtime bash tests/end-to-end/aspnetcore-minimal-api/run.sh
```

The script needs this repository's Release builds of `NetWasm.Compiler.Cli`, `NetWasm.CoreLib` and
`NetWasm.App.Ref` facades, the installed .NET 11 SDK with the ASP.NET Core 11 shared framework, and
`wasmtime` with the component model (`serve -Sp3`). It builds the app, compiles the component, runs
`wasmtime serve`, and checks `/`, `/weatherforecast`, `/openapi/v1.json`, `/docs` and a 404.

## The routing blocker

`UseRouting` and `UseEndpoints` add middleware through `UseMiddleware`, whose constructor factory is
compiled by `ActivatorUtilities.CreateFactory` (an expression tree). NetWasm currently throws:

- `Runtime reflection delegate creation is unavailable on NetWasm` — `MethodInfo.CreateDelegate` /
  `Delegate.CreateDelegate` used by the expression factory.
- `Delegate.Method reflection-based member access is not available` — `ActivatorUtilities`' static
  field `s_getServiceInfo` reads a delegate's method at type initialization, and
  `WebApplicationBuilder` (`CreateSlimBuilder`/`CreateEmptyBuilder`) loads that type during startup.

`MapGet` also passes `routeHandler.Method` to `RouteEndpointDataSource`, which reads the handler's
attributes. Until `Delegate.Method`, `MethodInfo.CreateDelegate` and the member-attribute subset that
`RouteEndpointDataSource` uses exist, the fixture keeps the standard `HttpContext` pipeline but maps
the paths itself and serves a hand-written OpenAPI document.

The rest of the ASP.NET Core path compiled cleanly once the shared framework assemblies joined the
NetWasm compile. The only platform-level surprises were:

- `Microsoft.Extensions.DependencyInjection.Abstractions`, `Hosting.Abstractions`, `Options` and
  `Primitives` live in the .NET runtime shared framework, not ASP.NET Core's; both are added.
- The `Logger<T>` implementation is in `Microsoft.Extensions.Logging.Abstractions`, not
  `Microsoft.Extensions.Logging`; the root names must say so.
- The closed options types DI asks for are not just `RouteOptions`: logging closes
  `LoggerFactoryOptions`, `LoggerFilterOptions`, and metrics closes `MetricsOptions`.

## Next steps

1. Implement `Delegate.Method` and `MethodInfo.CreateDelegate`/`Delegate.CreateDelegate` in NetWasm
   (the general reflection subset Native AOT supports).
2. Replace the manual path switch with `MapGet` and `UseRouting`/`UseEndpoints`, then use
   `AddOpenApi`/`MapOpenApi` instead of the static document.
3. Try the stock `dotnet new webapiaot` app (todos/weather) with `CreateSlimBuilder` and source-gen
   JSON.
4. Measure the component size and startup with the real routing stack.
