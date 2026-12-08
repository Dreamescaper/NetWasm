// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

// Blazor's "blazor-internal" JSImport module: the functions blazor.webassembly.js keeps on Blazor._internal, at any
// depth (Blazor._internal.navigationManager.enableNavigationInterception), looked up when each is called, as Mono's
// setModuleImports binds them. Each path is a function that calls the function at that path with its owner as this.
function forward(path) {
  const resolve = () => path.reduce((owner, name) => owner?.[name], globalThis.Blazor._internal);
  return new Proxy(function () {}, {
    get: (_, name) => typeof name === "string" ? forward([...path, name]) : undefined,
    apply(_, __, args) {
      const owner = path.slice(0, -1).reduce((value, name) => value?.[name], globalThis.Blazor._internal);
      const target = resolve();
      if (typeof target !== "function") {
        throw new TypeError(`Blazor._internal.${path.join(".")} is not a function`);
      }
      return target.apply(owner, args);
    },
  });
}

export const Blazor = { _internal: forward([]) };
