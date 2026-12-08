#!/usr/bin/env bash
# Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
# SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

# The development profile: no final optimization (the fastest compile, no wasm-opt) and Firefox, because Chromium's
# Liftoff can abort on the large no-opt module. It reuses run.sh, so it runs the same Home/Counter/Weather checks; the
# acceptance run stays run.sh with Oz and Chromium.
set -euo pipefail
fixture="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export BLAZOR_TEMPLATE_OPTIMIZATION="${BLAZOR_TEMPLATE_OPTIMIZATION:-None}"
export BLAZOR_TEMPLATE_BROWSER="${BLAZOR_TEMPLATE_BROWSER:-firefox}"
exec bash "$fixture/run.sh" "$@"
