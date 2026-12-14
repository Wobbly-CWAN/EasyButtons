#!/usr/bin/env bash
# One Easy Buttons self-test run on a CWAN game copy, through ModdingToolkit's shared runner (tools/selftest/run.sh), which
# refuses while a game runs, parks every other plugin, snapshots the copy's saves and config and the real Steam saves,
# and puts everything back on any exit. Settings come from local.env at the repo root.
# Usage: [COPY=<copy dir>] [CFG='Shots = true'] EasyButtonsSelfTest/run.sh [exe]   exe: "Wobbly Life_EOS.exe" (default) or "Wobbly Life.exe"
# Builds the mod and the test first, against TOOLKIT_VERSION (a package; FEED adds a local folder of packages) and KIT.
set -euo pipefail
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$repo/local.env" ] || { echo "Copy $repo/local.env.example to $repo/local.env and fill it in." >&2; exit 2; }
. "$repo/local.env"
[ "$(basename "${KIT:-}")" = ModdingToolkit.Testing.dll ] || { echo "KIT must be named ModdingToolkit.Testing.dll (BepInEx resolves the test's base class by file name): $KIT" >&2; exit 2; }
: "${TOOLKIT_REPO:?set TOOLKIT_REPO in local.env}" "${TK:?set TK in local.env}" "${KIT:?set KIT in local.env}" "${GAME_REF_COPY:?set GAME_REF_COPY in local.env}"
props=(-c Release -p:ToolkitVersion="${TOOLKIT_VERSION:-0.4.*}")
restore=()
[ -n "${NUGET_CONFIG:-}" ] && restore=(--configfile "$NUGET_CONFIG")
dotnet restore "$repo/EasyButtons/EasyButtons.csproj" -p:ToolkitVersion="${TOOLKIT_VERSION:-0.4.*}" "${restore[@]}" >/dev/null
dotnet build "$repo/EasyButtons/EasyButtons.csproj" "${props[@]}" --no-restore -nologo -v q
test_props=(-p:WobblyLifeDir="$GAME_REF_COPY" -p:KitDll="$KIT")
dotnet restore "$repo/EasyButtonsSelfTest/EasyButtonsSelfTest.csproj" -p:ToolkitVersion="${TOOLKIT_VERSION:-0.4.*}" "${test_props[@]}" "${restore[@]}" >/dev/null
dotnet build "$repo/EasyButtonsSelfTest/EasyButtonsSelfTest.csproj" "${props[@]}" "${test_props[@]}" --no-restore -nologo -v q
out="${OUT:-$WORK/easybuttons-selftest/runs/$(date +%Y%m%d-%H%M%S)}"
mkdir -p "$out"
TK="$TK" KIT="$KIT" OUT="$out" TIMEOUT="${TIMEOUT:-1500}" \
  PLUGINS="EasyButtons=$repo/EasyButtons/bin/Release/net472/EasyButtons.dll" \
  EXPECT="${EXPECT:-PASS Easy Buttons is on}" \
  bash "$TOOLKIT_REPO/tools/selftest/run.sh" cwan.easybuttonsselftest "$repo/EasyButtonsSelfTest/bin/Release/net472/EasyButtonsSelfTest.dll" "${1:-Wobbly Life_EOS.exe}"
