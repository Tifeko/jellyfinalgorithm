#!/usr/bin/env bash
# Builds and tests the plugin inside the .NET SDK container (no local SDK needed),
# then drops it into docker/plugins/ where the test server picks it up.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
source "$ROOT/scripts/engine.sh"

SDK_IMAGE="mcr.microsoft.com/dotnet/sdk:10.0"
OUT="$ROOT/docker/plugins/HomeAlgorithm"
VERSION="1.0.0.0"

mkdir -p "$ROOT/artifacts" "$OUT"

$ENGINE run --rm \
  -v "$ROOT":/src -w /src \
  -v homealgorithm-nuget:/root/.nuget/packages \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 \
  "$SDK_IMAGE" bash -c "
    set -e
    ${SKIP_TESTS:+true ||} dotnet test Jellyfin.Plugin.HomeAlgorithm.Tests -c Release --nologo -v q
    dotnet publish Jellyfin.Plugin.HomeAlgorithm -c Release -o /src/artifacts/publish --nologo -v q
  "

cp "$ROOT/artifacts/publish/Jellyfin.Plugin.HomeAlgorithm.dll" "$OUT/"
cat > "$OUT/meta.json" <<JSON
{
  "category": "General",
  "changelog": "",
  "description": "Replaces the home page with recommendations based on what you've watched.",
  "guid": "c31dcff3-91dc-4bbc-b084-eb37d7cef40e",
  "name": "Home Algorithm",
  "overview": "Personalised home page: continue watching, top picks, because you watched, new releases.",
  "owner": "local",
  "targetAbi": "12.4.0.0",
  "timestamp": "$(date -u +%Y-%m-%dT%H:%M:%SZ)",
  "version": "$VERSION",
  "status": "Active",
  "autoUpdate": false,
  "assemblies": ["Jellyfin.Plugin.HomeAlgorithm.dll"]
}
JSON
echo "Built -> $OUT"
