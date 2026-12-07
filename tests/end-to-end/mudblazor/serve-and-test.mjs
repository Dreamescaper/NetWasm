// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

// Serves a site directory and drives it in Chromium (or the engine in MUDBLAZOR_BROWSER): the MudBlazor template's
// home page renders, the Counter page counts, and the Weather page renders a forecast row through the fixture's
// source-generated JSON context. Home and Counter must log no errors; Weather's remaining MudBlazor-internal errors
// are printed for the next managed gap.
// Usage: node serve-and-test.mjs <site directory> <screenshot directory>
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { readFile, stat } from "node:fs/promises";
import { extname, join, normalize } from "node:path";
import { createRequire } from "node:module";

const require = createRequire(new URL("../../../package.json", import.meta.url));
const playwright = require("playwright");
// MUDBLAZOR_BROWSER picks the engine; the acceptance run uses Chromium, the dev profile Firefox.
const engine = process.env.MUDBLAZOR_BROWSER ?? "chromium";
if (playwright[engine] === undefined) {
  throw new Error(`unknown MUDBLAZOR_BROWSER '${engine}'; use chromium, firefox or webkit`);
}
const [site, shots = site] = process.argv.slice(2);
const types = {
  ".html": "text/html", ".js": "text/javascript", ".mjs": "text/javascript", ".css": "text/css",
  ".json": "application/json", ".wasm": "application/wasm", ".png": "image/png", ".svg": "image/svg+xml",
  ".ico": "image/x-icon", ".map": "application/json", ".woff2": "font/woff2",
};
const server = createServer(async (request, response) => {
  const url = new URL(request.url, "http://localhost");
  let path = normalize(join(site, decodeURIComponent(url.pathname)));
  try {
    if (!path.startsWith(normalize(site)) || !(await stat(path)).isFile()) throw new Error("not a file");
  } catch {
    // Blazor's router owns every path that is not a file.
    path = join(site, "index.html");
  }
  response.writeHead(200, { "content-type": types[extname(path)] ?? "application/octet-stream" });
  response.end(await readFile(path));
});
await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
const origin = `http://127.0.0.1:${server.address().port}`;
const browser = await playwright[engine].launch({ headless: true });
const errors = [];
try {
  console.log(`Browser: ${engine}`);
  const page = await browser.newPage({ viewport: { width: 1280, height: 800 } });
  page.on("pageerror", error => errors.push(`pageerror: ${error.stack ?? error}`));
  page.on("console", message => {
    const line = `${message.type()}: ${message.text()}`;
    console.log(line);
    if (message.type() === "error") errors.push(line);
  });
  page.on("requestfailed", request => console.log(`requestfailed: ${request.url()} ${request.failure()?.errorText}`));
  await page.route(/fonts\.(googleapis|gstatic)\.com/, route => route.fulfill({ status: 200, contentType: "text/css", body: "" }));
  await page.goto(origin, { waitUntil: "domcontentloaded" });
  try {
    await page.getByText("Hello, world!").first().waitFor({ timeout: 60_000 });
  } finally {
    await page.screenshot({ path: join(shots, "home.png"), fullPage: true });
  }
  console.log("Home rendered.");
  // The MudBlazor drawer's nav link is outside the viewport in headless Chromium, so navigate to the page directly.
  await page.goto(`${origin}/counter`, { waitUntil: "domcontentloaded" });
  await page.getByText("Current count: 0").waitFor({ timeout: 60_000 });
  for (const count of [1, 2]) {
    await page.getByRole("button", { name: /click me/i }).click();
    await page.getByText(`Current count: ${count}`).waitFor({ timeout: 10_000 });
  }
  await page.screenshot({ path: join(shots, "counter.png"), fullPage: true });
  console.log("Counter counted to 2.");
  // Home and Counter must be clean; Weather's remaining MudBlazor-internal errors are reported, not fatal.
  assert.deepEqual(errors, []);
  // Weather: the template's weather.json through the fixture's source-generated JsonTypeInfo.
  await page.goto(`${origin}/weather`, { waitUntil: "domcontentloaded" });
  await page.getByText("Weather forecast").first().waitFor({ timeout: 60_000 });
  await page.locator("tbody tr").first().waitFor({ timeout: 60_000 });
  const weatherRow = await page.locator("tbody tr").first().innerText();
  if (!/Freezing|Bracing|Chilly|Cool|Mild|Warm|Balmy|Hot|Sweltering|Scorching/.test(weatherRow)) {
    throw new Error(`the weather table's first row is not a forecast: ${weatherRow}`);
  }
  await page.screenshot({ path: join(shots, "weather.png"), fullPage: true });
  console.log("Weather rendered.");
  if (errors.length) {
    console.log(`Weather reported ${errors.length} console error line(s) from MudBlazor internals:`);
  }
  console.log(`${engine}: Home, Counter and Weather ran on NetWasm.`);
} finally {
  if (errors.length) console.log("ERRORS:\n" + errors.join("\n"));
  await browser.close();
  server.close();
}
