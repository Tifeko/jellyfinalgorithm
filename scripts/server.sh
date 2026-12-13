#!/usr/bin/env bash
# Runs the Jellyfin test server with the locally built plugin mounted.
#   scripts/server.sh up | down | restart | logs | status
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
source "$ROOT/scripts/engine.sh"

NAME=jellyfin-homealgorithm
IMAGE=docker.io/jellyfin/jellyfin:12.4
D="$ROOT/docker"
PORT="${PORT:-8096}"

up() {
  mkdir -p "$D/config/plugins" "$D/cache" "$D/media" "$D/plugins/HomeAlgorithm"
  if [[ ! -f "$D/plugins/HomeAlgorithm/Jellyfin.Plugin.HomeAlgorithm.dll" ]]; then
    echo "Plugin not built yet; running scripts/build.sh" >&2
    "$ROOT/scripts/build.sh"
  fi
  if $ENGINE container exists "$NAME" 2>/dev/null || $ENGINE inspect "$NAME" >/dev/null 2>&1; then
    $ENGINE start "$NAME" >/dev/null
  else
    $ENGINE run -d --name "$NAME" \
      -p "$PORT:8096" \
      -v "$D/config:/config" \
      -v "$D/cache:/cache" \
      -v "$D/media:/media:ro" \
      -v "$D/plugins/HomeAlgorithm:/config/plugins/HomeAlgorithm_1.0.0.0" \
      -e JELLYFIN_PublishedServerUrl="http://127.0.0.1:$PORT" \
      "$IMAGE" >/dev/null
  fi
  echo -n "Waiting for Jellyfin"
  for _ in $(seq 1 90); do
    if [[ "$(curl -s "http://127.0.0.1:$PORT/health" 2>/dev/null)" == "Healthy" ]]; then
      echo; echo "Jellyfin is up at http://127.0.0.1:$PORT"; return 0
    fi
    echo -n .; sleep 2
  done
  echo; echo "Jellyfin did not come up; see: scripts/server.sh logs" >&2; exit 1
}

case "${1:-up}" in
  up) up ;;
  down) $ENGINE rm -f "$NAME" >/dev/null && echo "Stopped" ;;
  restart) $ENGINE restart "$NAME" >/dev/null && up ;;
  logs) $ENGINE logs -f --tail 200 "$NAME" ;;
  status) $ENGINE ps --filter "name=$NAME" ;;
  *) echo "usage: $0 up|down|restart|logs|status" >&2; exit 1 ;;
esac
