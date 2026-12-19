#!/usr/bin/env bash
# One Easy Buttons self-test run through ModdingToolkit's runner (tools/selftest/run), which refuses while a game runs,
# parks every other plugin, snapshots the copy's saves and config, and puts everything back on any exit. Settings come
# from local.env at the repo root.
# Usage: EasyButtonsSelfTest/run.sh [runner options]     e.g.  --on laptop --exe steam    or   --on laptop --edition gp
# Builds the mod and the test for both editions first (against TOOLKIT_PACKAGE and KIT_DIR), then runs the edition's
# builds: net472 for Steam, net6.0 for --edition gp. Any runner option passes through (--help lists them).
set -euo pipefail
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$repo/local.env" ] || { echo "Copy $repo/local.env.example to $repo/local.env and fill it in." >&2; exit 2; }
. "$repo/local.env"
: "${TOOLKIT_REPO:?set TOOLKIT_REPO in local.env}" "${KIT_DIR:?set KIT_DIR in local.env}"
props=(-c Release -nologo -v q -p:KitDir="$KIT_DIR")
[ -n "${TOOLKIT_PACKAGE:-}" ] && props+=(-p:ToolkitPackageVersion="$TOOLKIT_PACKAGE")
[ -n "${NUGET_CONFIG:-}" ] && props+=(-p:RestoreConfigFile="$NUGET_CONFIG")
dotnet build "$repo/EasyButtonsSelfTest/EasyButtonsSelfTest.csproj" "${props[@]}"   # builds the mod too

tfm=net472; tk=${TK:-}
for a in "$@"; do [ "$a" = gp ] && { tfm=net6.0; tk=${TK_IL2CPP:-}; }; done
args=("$repo/EasyButtonsSelfTest/bin/Release/$tfm/EasyButtonsSelfTest.dll"
      --kit "$KIT_DIR/$tfm/ModdingToolkit.Testing.dll"
      --plugin "EasyButtons=$repo/EasyButtons/bin/Release/$tfm/EasyButtons.dll"
      --expect "PASS Easy Buttons is on" --timeout "${TIMEOUT:-1500}")
[ -n "$tk" ] && args+=(--tk "$tk")
exec "$TOOLKIT_REPO/tools/selftest/run" "${args[@]}" "$@"
