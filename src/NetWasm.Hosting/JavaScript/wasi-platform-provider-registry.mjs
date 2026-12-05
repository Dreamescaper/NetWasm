// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

import { createPlatformProviderRegistry } from "./platform-provider-registry.mjs";

// Registers each provider of NetWasm's WASI 0.3 platform catalog. One execution request
// gets one import set, created on its first provider and released after the execution.

const factoryKeys = ["catalog", "createImports", "validateProviderMetadata"];
const catalogKeys = ["providers", "schema", "witSha256", "world"];
const providerKeys = ["capability", "functions", "module"];
const importSetKeys = ["imports", "release"];
const world = "netwasm:hosting-platform/wasi@1.0.0";

export function createWasiPlatformProviderRegistry(options) {
  assertExactDataObject(options, factoryKeys, "WASI platform provider registry options");
  if (typeof options.createImports !== "function"
      || typeof options.validateProviderMetadata !== "function") {
    throw new TypeError("WASI import factory and provider metadata validator are required");
  }
  const providers = readCatalog(options.catalog);
  const importSets = new WeakMap();
  const openImports = request => {
    let importSet = importSets.get(request);
    if (importSet === undefined) {
      importSet = readImportSet(options.createImports(request));
      importSets.set(request, importSet);
    }
    return importSet.imports;
  };
  const registry = createPlatformProviderRegistry({
    registrations: providers.map(provider => Object.freeze({
      provider,
      createSource(request) {
        const imports = openImports(request);
        // A module the platform's import factory omitted is bound to failing stubs, not rejected: the application
        // world imports it (it is in the catalog), but the guest may never call it. Binding every member lazily keeps
        // startup working and reports the missing capability only if the program reaches it.
        if (!Object.hasOwn(imports, provider.module)) {
          return missingModule(provider.module, provider);
        }
        const source = imports[provider.module];
        if (source === null || typeof source !== "object" || Array.isArray(source)) {
          throw new TypeError(`WASI platform import set does not provide module '${provider.module}'`);
        }
        return source;
      },
    })),
    validateProviderMetadata: options.validateProviderMetadata,
  });
  return Object.freeze({
    resolve: registry.resolve,
    async release(request) {
      const importSet = importSets.get(request);
      if (importSet === undefined) return;
      importSets.delete(request);
      await importSet.release();
    },
  });
}

// A module the platform import factory did not supply. Every member is a callable that throws the same error only
// when the guest calls it. A resource member also needs a prototype and static members: the generated adapter reads
// `Resource.prototype.method` and `Resource.create` while it builds its bindings, so the stub is constructor-shaped
// and resolves every unknown member to itself. The proxy deliberately hides `then`, so awaiting the source does not
// treat it as a thenable and call a stub during startup.
function missingModule(module, provider) {
  const fail = () => {
    throw new TypeError(`the host provides no '${module}'`);
  };
  const names = Object.freeze([...new Set(provider.functions.map(value => value.name))]);

  const memberHandler = {
    get(target, property, receiver) {
      if (property === "then") return undefined;
      if (property === Symbol.hasInstance) return () => true;
      if (property === Symbol.toStringTag) return "NetWasmMissingMember";
      const descriptor = Reflect.getOwnPropertyDescriptor(target, property);
      return descriptor !== undefined ? Reflect.get(target, property, receiver) : member;
    },
    getOwnPropertyDescriptor(target, property) {
      const descriptor = Reflect.getOwnPropertyDescriptor(target, property);
      return descriptor ?? (typeof property === "string"
        ? { configurable: true, enumerable: true, writable: false, value: member }
        : undefined);
    },
    has() {
      return true;
    },
    apply() {
      fail();
    },
  };
  const prototypeHandler = {
    get(_target, property) {
      return property === Symbol.toStringTag ? "NetWasmMissingPrototype" : member;
    },
    getOwnPropertyDescriptor(_target, property) {
      return typeof property === "string"
        ? { configurable: true, enumerable: true, writable: false, value: member }
        : undefined;
    },
    has() {
      return true;
    },
  };
  let member;
  member = new Proxy(function () { fail(); }, memberHandler);
  member.prototype = new Proxy(Object.create(null), prototypeHandler);

  return new Proxy(Object.create(null), {
    get(_target, property) {
      if (property === "then") return undefined;
      return property === Symbol.toStringTag ? "NetWasmMissingModule" : member;
    },
    getOwnPropertyDescriptor(_target, property) {
      return typeof property === "string"
        ? { configurable: true, enumerable: true, writable: false, value: member }
        : undefined;
    },
    ownKeys() {
      return names;
    },
    has(_target, property) {
      return typeof property === "string" && property !== "then";
    },
  });
}

function readImportSet(value) {
  assertExactDataObject(value, importSetKeys, "WASI import set");
  if (!Object.isFrozen(value) || value.imports === null || typeof value.imports !== "object"
      || typeof value.release !== "function") {
    throw new TypeError("WASI import set is incomplete");
  }
  return value;
}

function readCatalog(catalog) {
  assertExactDataObject(catalog, catalogKeys, "WASI platform catalog");
  if (!Object.isFrozen(catalog) || catalog.schema !== 2 || catalog.world !== world
      || typeof catalog.witSha256 !== "string" || !/^[0-9a-f]{64}$/u.test(catalog.witSha256)
      || !Array.isArray(catalog.providers) || !Object.isFrozen(catalog.providers)
      || catalog.providers.length === 0) {
    throw new TypeError("WASI platform catalog is incompatible");
  }
  for (const provider of catalog.providers) {
    assertExactDataObject(provider, providerKeys, "WASI platform provider");
    if (!Object.isFrozen(provider)
        || typeof provider.module !== "string" || provider.module.length === 0
        || !Array.isArray(provider.functions) || !Object.isFrozen(provider.functions)) {
      throw new TypeError("WASI platform provider is incomplete");
    }
  }
  return catalog.providers;
}

function assertExactDataObject(value, keys, label) {
  if (value === null || typeof value !== "object" || Array.isArray(value)
      || Object.getOwnPropertySymbols(value).length !== 0) {
    throw new TypeError(`${label} is invalid`);
  }
  const prototype = Object.getPrototypeOf(value);
  const descriptors = Object.getOwnPropertyDescriptors(value);
  const actualKeys = Object.keys(descriptors).sort();
  if (prototype !== null && prototype !== Object.prototype
      || actualKeys.length !== keys.length
      || actualKeys.some((key, index) => key !== keys[index])
      || Object.values(descriptors).some(
        descriptor => !descriptor.enumerable || !("value" in descriptor))) {
    throw new TypeError(`${label} shape is invalid`);
  }
}
