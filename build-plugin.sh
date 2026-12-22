#!/usr/bin/env bash
# Builds the installable plugin into artifacts/Hopparr_<version>. Needs bun on the host.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"
web=src/Hopparr.Plugin/Web
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Hopparr.Plugin/Hopparr.Plugin.csproj)"
bunx --package typescript@5.9.3 tsc -p "$web"
bun build "$web/main.ts" "$web/settings.ts" --outdir src/Hopparr.Plugin/obj/web
./dev.sh publish src/Hopparr.Plugin -c Release -o "artifacts/Hopparr_$version"
