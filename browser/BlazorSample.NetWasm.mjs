const startup = Object.freeze({
  buildFingerprint: "64cfe2effb999b0a8a96ae7bc70eae9f3e520a0995cb5fee35ac9f2f65ba027c",
  manifestSha256: "d091cc239a5012c5c7664f3a4e68e30539bd754938ef9c568fc5bfd89075eb4f",
});
const exports = Object.freeze(["BeginInvokeDotNet","EndInvokeJS","InvokeDotNet","ReceiveByteArrayFromJS","RunMain","UpdateRootComponentsCore"]);
const page = import("./netwasm.page.mjs");
page.catch(() => {});
if (typeof document !== "undefined" && document.head !== null) {
  for (const path of ["./netwasm.page.mjs","./netwasm.runtime.B1liDhCP.mjs","./netwasm.runtime.BtsZq8ua.mjs","./netwasm.runtime.C_zQd_o6.mjs","./netwasm.runtime.DFloXpyi.mjs","./netwasm.runtime.DOOVqDDl.mjs","./netwasm.runtime.filesystem.Sa93wYYc.mjs","./netwasm.runtime.http.C9CMEiiV.mjs","./netwasm.runtime.lqDkKBc_.mjs","./netwasm.runtime.page.a0Huou1O.mjs"]) {
    const link = document.createElement("link");
    link.rel = "modulepreload";
    link.href = new URL(path, import.meta.url).href;
    document.head.append(link);
  }
}
const prefetched = new Map();
for (const path of ["deployment.json","BlazorSample.NetWasm.wasm","BlazorSample.NetWasm.raw-adapter.mjs","runtime-layout.json","interop.json","BlazorSample.NetWasm.wasm.type-symbols"]) {
  const url = new URL(path, import.meta.url).href;
  const response = fetch(url);
  response.catch(() => {});
  prefetched.set(url, response);
}
let loaded = null;
page.then(module => { loaded = module; }, () => {});
export async function mount(guestPath, source) {
  return (await page).mount(guestPath, source);
}
export async function sync(guestPath) {
  return (await page).sync(guestPath);
}
export function unmount(guestPath) {
  if (loaded === null) throw new TypeError(`'${guestPath}' is not mounted`);
  return loaded.unmount(guestPath);
}
export function open(options) {
  return page.then(({ openPage }) => openPage(Object.freeze({ exports, options, prefetched, startup })));
}
