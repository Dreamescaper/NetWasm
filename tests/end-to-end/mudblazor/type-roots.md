# Finding the types to list in `Type.GetType`

NetWasm is a closed-world compiler: `Type.MakeGenericType` only finds a closed generic type that was
compiled. Microsoft DI closes open generic registrations at run time, for example

```csharp
services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
services.AddOptions(); // IOptions<> -> UnnamedOptionsManager<>, IOptionsMonitor<> -> OptionsMonitor<>, ...
```

so `Logger<ComponentStatePersistenceManager>` or `UnnamedOptionsManager<ResizeOptions>` must exist in the
compiled program even though no source file names them. The application supplies that list explicitly with
constant `Type.GetType` names. The compiler folds each call to a type token and keeps the named type and its
public constructors. This is the same pattern Native AOT/trimming applications use for reflection-visible
types; Native AOT can also close reference-type generics from shared canonical code, which NetWasm does not
do yet.

This document describes how to find the list and how to keep it accurate.

## What to list

List the closed **implementation** type, not the service interface:

- `Logger<T>` for each `ILogger<T>` the container resolves;
- `UnnamedOptionsManager<T>` for each `IOptions<T>`;
- `OptionsManager<T>` for each `IOptionsSnapshot<T>`;
- `OptionsMonitor<T>` for each `IOptionsMonitor<T>`;
- `OptionsFactory<T>` and `OptionsMonitorCache<T>` for the option types whose monitor/manager is actually
  constructed (they are constructor dependencies, not one per option type by default);
- `ConfigurationChangeTokenSource<T>` / other `IOptionsChangeTokenSource<T>` implementations if resolved;
- `StringLocalizer<T>` / other open-generic implementations if the app resolves them.

Do **not** build a Cartesian product of every implementation for every option type. `OptionsMonitor<T>` is
needed only where `IOptionsMonitor<T>` is resolved; `OptionsManager<T>` only where
`IOptionsSnapshot<T>` is resolved; `OptionsFactory<T>`/`OptionsMonitorCache<T>` only for the monitor/manager
that is constructed. Unused entries cost module size and add nothing.

## Finding the closed types

### 1. Runtime errors, one at a time

The compiler's missing-type error names the type it could not find:

```text
The program does not use Microsoft.Extensions.Logging.Logger`1[Foo], and NetWasm cannot create types at run time.
```

Add that closed type to the list, rebuild, and repeat. This is reliable but slow for a large list; use it to
finish after the static inventory below.

### 2. Scan the DI registrations in IL

The registration pairs are visible in metadata:

- `ServiceDescriptor.Singleton/Scoped/Transient(Type service, Type implementation)`;
- `IServiceCollection.Add/TryAdd/Replace` with a `ServiceDescriptor`;
- generic `AddSingleton<TService, TImplementation>()` / `TryAddScoped<TService, TImplementation>()`
  (closed pairs, no closure needed);
- `typeof(Open<>)` operands of those calls.

For each open pair `(serviceOpen, implementationOpen)`, find the closed service types the program uses:

- constructor parameters of component/service types the container activates;
- `GetRequiredService<T>()` / `GetService(typeof(T))` / `GetKeyedService...`;
- `[Inject]` properties and component parameters;
- `IEnumerable<T>` / `IOptionsChangeTokenSource<T>` constructor dependencies.

Close the implementation over the same type arguments. A small IL scan with `Mono.Cecil` or
`System.Reflection.Metadata` is enough; `ilspycmd` is convenient for reading a specific registration:

```bash
ilspycmd src/.../Some.dll -o /tmp/some
grep -n 'typeof(.*<>)\|AddSingleton\|AddOptions' /tmp/some/*.cs
```

### 3. Compiler statistics while the closure exists

Before the registration-pair closure is removed, set:

```bash
NETWASM_OPENROOTS_STATS=1 dotnet publish ...
```

It writes `openroots-stats.log` (or the path in the variable) with the open definitions and the exact
instances the closure yielded, for example:

```text
OPENROOTS opens=5 targets=... yielded=15 distinct=15
  by definition: 5x ...UnnamedOptionsManager`1; 5x ...OptionsManager`1; 1x ...OptionsMonitor`1; ...
  instances: ...UnnamedOptionsManager`1<[MudBlazor]MudBlazor.Services.ResizeOptions>; ...
```

That list is the authoritative seed for the explicit `Type.GetType` list. Record it before deleting the
closure. For the MudBlazor fixture it was roughly 17 loggers plus 15-17 option implementations, not the
upper bound of all five implementations per option type.

### 4. Transitive constructor dependencies

An implementation can need another open-generic implementation through its constructor. For example
`OptionsMonitor<T>` takes `IOptionsFactory<T>`, `IOptionsMonitorCache<T>` and
`IEnumerable<IOptionsChangeTokenSource<T>>`. If the monitor is constructed, its factory/cache/change-token
implementations for the same `T` must also be closed. Follow constructor parameter types the same way the
closure did; do not assume the top-level service is the whole list.

## Naming a type

Use the .NET assembly-qualified name syntax. The compiler resolves it from metadata, so internal types are
fine even though C# cannot name them.

```text
Namespace.Type, Assembly
Namespace.Def`1[[Argument, ArgumentAssembly]], DefinitionAssembly
Namespace.Outer+Inner, Assembly
Namespace.Def`2[[A, AAssembly], [B, BAssembly]], DefinitionAssembly
```

Examples:

```csharp
_ = Type.GetType(
    "Microsoft.Extensions.Logging.Logger`1[[Microsoft.AspNetCore.Components.Infrastructure.ComponentStatePersistenceManager, Microsoft.AspNetCore.Components]], Microsoft.Extensions.Logging");

_ = Type.GetType(
    "Microsoft.Extensions.Options.UnnamedOptionsManager`1[[MudBlazor.Services.ResizeOptions, MudBlazor]], Microsoft.Extensions.Options");
```

Rules:

- use the assembly that **defines** the type; a facade/forwarder may need its target assembly;
- nested types use `+`;
- generic arguments use `[[...]]`, one per argument, comma-separated;
- arrays use `[]`, not the generic syntax;
- the assembly name is the assembly identity, not a file path;
- `Type.GetType` returns `null` for a wrong name; add a guard so a typo fails at startup instead of silently
  leaving the type out.

## Where to put the calls

The calls must be in a method the compiler reaches. In the MudBlazor fixture they live in
`NetWasmTypeRoots.Preserve()`, which `RunMain` calls before Blazor starts:

```csharp
public static void Preserve()
{
    Require("Microsoft.Extensions.Logging.Logger`1[[...]], Microsoft.Extensions.Logging");
    Require("Microsoft.Extensions.Options.UnnamedOptionsManager`1[[...]], Microsoft.Extensions.Options");
}

private static void Require(string name)
{
    if (Type.GetType(name) is null)
    {
        throw new InvalidOperationException("The type root was not kept: " + name);
    }
}
```

A `Type.GetType` call in dead code is not reached, so it roots nothing. The compiler rewrites a constant
call to a type token; the guard verifies the name resolved.

## Verifying and iterating

1. Build and run the fixture; if a type is missing, the runtime error names it. Add it.
2. If `Type.GetType` returns null, check the assembly name, the nested `+`, the generic argument brackets, and
   whether the defining assembly is the one in the closure (facades/forwarders).
3. Remove entries once a closed type is no longer resolved; every entry keeps constructors and dependencies.
4. Compare module size before and after: `Type.GetType` roots are cheap for a handful of types, but a
   Cartesian list of unused option implementations is not.
5. Keep the list in the application/fixture, not in the compiler. It is app-specific; NetWasm's general
   mechanisms are the Type-value dataflow, `DynamicallyAccessedMembers`, `DynamicDependency`, and
   constant-name `Type.GetType` resolution.

## Native AOT comparison

Native AOT handles reference-type generic closures through universal canonical generics: one shared
implementation plus a runtime type loader. NetWasm specializes every closed instantiation and has no
canonical sharing yet, so the application must enumerate the closed types. That is why this list exists and
why canonical generic sharing is a separate, deferred platform feature.
