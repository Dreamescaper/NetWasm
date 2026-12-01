// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { pathToFileURL } from "node:url";
import { chromium } from "playwright";

const [wasmFile, manifestFile] = process.argv.slice(2);
assert.ok(wasmFile && manifestFile, "usage: run-browser.mjs <linked wasm> <interop.json>");
const origin = "http://netwasm-counter.test";
const repo = new URL("../../../", import.meta.url);
const fixtureFiles = new Map([
  ["/", [new URL("index.html", import.meta.url), "text/html"]],
  ["/browser.mjs", [new URL("browser.mjs", import.meta.url), "text/javascript"]],
  ["/counter.wasm", [pathToFileURL(wasmFile), "application/wasm"]],
  ["/interop.json", [pathToFileURL(manifestFile), "application/json"]],
]);
const supportModule = /^\/(?:src\/(?:NetWasm\.Runtime|NetWasm\.Hosting\/JavaScript)\/[\w.-]+|tests\/NetWasm\.Runtime\.Tests\/(?:runtime-contract|read-only-asset|output-stream)-imports|tests\/NetWasm\.Compiler\.Tests\/Correctness\/unprovided-wasi-imports)\.mjs$/;

const browser = await chromium.launch({ headless: true });
try {
  const page = await browser.newPage();
  const errors = [];
  page.on("pageerror", error => errors.push(String(error)));
  page.on("console", message => {
    if (message.type() === "error") errors.push(message.text());
  });
  await page.route(`${origin}/**`, async route => {
    const { pathname } = new URL(route.request().url());
    const file = fixtureFiles.get(pathname)
      ?? (supportModule.test(pathname) ? [new URL(pathname.slice(1), repo), "text/javascript"] : null);
    if (!file) {
      await route.abort();
      return;
    }
    const [url, contentType] = file;
    await route.fulfill({ body: await readFile(url), contentType });
  });
  await page.goto(origin);
  const output = page.locator("#app output");
  await output.waitFor({ timeout: 10_000 });
  const child = await output.elementHandle();
  assert.equal(await output.textContent(), "0");
  const increment = page.getByRole("button", { name: "Increment" });
  for (const count of ["1", "2"]) {
    await increment.click();
    assert.equal(await output.textContent(), count);
    assert.equal(await child.evaluate(element => element === document.querySelector("#app output")), true);
  }
  assert.deepEqual(errors, []);
  console.log("Razor counter rendered 0, 1, and 2 in Chromium.");
} finally {
  await browser.close();
}
