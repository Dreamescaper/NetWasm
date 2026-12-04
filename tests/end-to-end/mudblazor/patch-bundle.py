# Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
# SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

# Applies this repository's raw-import-composer change (a host without an interface binds its resource helpers) to the
# 0.16.0 hosting bundle a publish wrote, until the deployment's hosting comes from this repository.
import re, sys
from pathlib import Path
browser = Path(sys.argv[1])
for chunk in browser.glob("*.mjs"):
    s = chunk.read_text()
    old = "if(n===void 0){let t=Vc(r,e.module,`raw import provider`);if(typeof t!=`object`||!t)throw TypeError(`raw import provider '${e.module}' is unavailable`);if(n=Vc(t,e.name,`raw import member`),n===void 0)throw TypeError(`raw import '${e.module}.${e.name}' is unavailable`)}"
    if old not in s:
        continue
    new = ("if(n===void 0){let t=Vc(r,e.module,`raw import provider`);"
           "if((typeof t!=`object`||!t)&&__oh(e.module)){let m=e.module;n=()=>{throw TypeError(`the host provides no '${m}'`)}}"
           "else{if(typeof t!=`object`||!t)throw TypeError(`raw import provider '${e.module}' is unavailable`);if(n=Vc(t,e.name,`raw import member`),n===void 0)throw TypeError(`raw import '${e.module}.${e.name}' is unavailable`)}}")
    anchor = "let o=Object.create(null);for(let e of n.imports){let t=Rc(e.module,e.name)"
    helper = ("let __oh=m=>n.imports.every(d=>d.module!==m||d.kind===`function`&&(/^\\[(stream|future)-[a-z-]+-\\d+\\]/.test(d.name)"
              "||/^\\[resource-drop\\]/.test(d.name)||/^[a-z0-9-]+_drop$/.test(d.name)));")
    assert anchor in s
    chunk.write_text(s.replace(old, new, 1).replace(anchor, helper + anchor, 1))
    print(f"patched {chunk.name}")
