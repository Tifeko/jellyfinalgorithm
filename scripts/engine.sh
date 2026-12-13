#!/usr/bin/env bash
# Picks a usable container engine: docker if its daemon is reachable, else podman.
if [[ -n "${ENGINE:-}" ]]; then
  :
elif docker info >/dev/null 2>&1; then
  ENGINE=docker
elif command -v podman >/dev/null 2>&1; then
  ENGINE=podman
else
  echo "Need docker (with daemon access) or podman." >&2
  exit 1
fi
export ENGINE
