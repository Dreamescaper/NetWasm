// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

import { instantiateNetWasm } from "/src/NetWasm.Runtime/browser-host.mjs";
import { createRuntimeContractImports } from "/tests/NetWasm.Runtime.Tests/runtime-contract-imports.mjs";
import { createReadOnlyAssetImports } from "/tests/NetWasm.Runtime.Tests/read-only-asset-imports.mjs";
import { createOutputStreamImports } from "/tests/NetWasm.Runtime.Tests/output-stream-imports.mjs";
import { addUnprovidedWasiImports } from "/tests/NetWasm.Compiler.Tests/Correctness/unprovided-wasi-imports.mjs";

const [module, manifest] = await Promise.all([
  WebAssembly.compileStreaming(fetch("/counter.wasm")),
  fetch("/interop.json").then(response => response.json()),
]);
let managed;
const exports = () => managed.instance.exports;
const memory = () => exports().memory;
const decoder = new TextDecoder();
const runtimeModules = addUnprovidedWasiImports(WebAssembly.Module.imports(module), {
  ...createRuntimeContractImports("wasm32", memory, exports),
  ...createReadOnlyAssetImports("wasm32", memory,
    (size, alignment) => exports().component_realloc(0, 0, alignment, size)),
  ...createOutputStreamImports("wasm32", memory,
    bytes => console.log(decoder.decode(bytes)), bytes => console.error(decoder.decode(bytes))),
}, "Razor counter host");
managed = await instantiateNetWasm({
  module,
  manifest,
  runtimeModules,
  managedExceptionReporting: { reportImmediate: event => console.error(event.message) },
});

// This fixture applies the child's text from the managed renderer's batches.
// The browser click is sent to the Blazor event handler recorded in the batch.
const button = document.createElement("button");
button.textContent = "Increment";
const output = document.createElement("output");
output.textContent = managed.exports.Mount();
button.addEventListener("click", () => {
  output.textContent = managed.exports.Click();
});
document.querySelector("#app").append(button, output);
