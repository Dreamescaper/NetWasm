// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

// NetWasm's stand-in for .NET's _framework/dotnet.js. blazor.webassembly.js imports it and drives the runtime through
// the part of .NET's RuntimeAPI it uses: create(), getConfig(), setModuleImports(), getAssemblyExports() and runMain().
// The application is a NetWasm JsModule (browser/MudSample.NetWasm.mjs): its exports include Blazor's own [JSExport]s,
// and RunMain runs the application's Main. Blazor's "blazor-internal" imports are bound by the module itself, which
// forwards each call to Blazor._internal.

const applicationModule = new URL("../browser/MudSample.NetWasm.mjs", import.meta.url);
const mainAssemblyName = "MudSample";

let moduleConfig = {};
let applicationEnvironment;
const environmentVariables = {};
let loadedConfig;
let application;

async function openApplication() {
  application ??= (async () => {
    try {
      const { open } = await import(applicationModule);
      const opened = await open({
        environment: environmentVariables,
        stdout: line => console.log(line),
        stderr: line => console.error(line),
      });
      opened.failure.then(error => error && console.error("NetWasm application failed:", error));
      return opened;
    } catch (error) {
      console.error("NetWasm open failed:", error?.stack ?? error);
      throw error;
    }
  })();
  return application;
}

const runtime = {
  INTERNAL: {},
  getConfig: () => loadedConfig,
  setModuleImports() {
    // The JsModule binds its import modules itself; see blazor-internal.mjs.
  },
  async getAssemblyExports() {
    // .NET returns the assembly's exports by namespace and type; the JsModule names each export by method, so any
    // path of namespace and type names, as Microsoft.AspNetCore.Components.WebAssembly.Services
    // .DefaultWebAssemblyJSRuntime, reaches the same exports.
    return pathTo(await openApplication(), 6);
  },
  async runMain() {
    const opened = await openApplication();
    try {
      return await opened.RunMain();
    } catch (error) {
      // Blazor logs only the message: report the managed exception's type and stack too.
      if (error?.managed) {
        console.error(`${error.managed.typeName}: ${error.managed.message}\n${error.managed.stackTrace ?? ""}`);
        console.error(`NetWasm managed record: ${JSON.stringify(error.managed)}`);
      }
      throw error;
    }
  },
  invokeLibraryInitializers: async () => {},
};

// A path of the given depth of namespace and type names through to the exports.
function pathTo(exports, depth) {
  if (depth === 0) return exports;
  return new Proxy({}, { get: () => pathTo(exports, depth - 1) });
}

export const dotnet = {
  withModuleConfig(config) { moduleConfig = config ?? {}; return this; },
  withApplicationCulture() { return this; },
  withApplicationEnvironment(environment) { applicationEnvironment = environment; return this; },
  withResourceLoader() { return this; },
  withConfig() { return this; },
  withEnvironmentVariables(variables) { Object.assign(environmentVariables, variables); return this; },
  withEnvironmentVariable(name, value) { environmentVariables[name] = value; return this; },
  async download() {},
  async create() {
    environmentVariables.__BLAZOR_WEBASSEMBLY_OUT_OF_PROCESS_RENDERER = "true";
    loadedConfig = {
      mainAssemblyName,
      applicationEnvironment: applicationEnvironment ?? "Production",
      environmentVariables,
      resources: {},
      debugLevel: 0,
    };
    await moduleConfig.onConfigLoaded?.(loadedConfig);
    return runtime;
  },
};

export default dotnet;
