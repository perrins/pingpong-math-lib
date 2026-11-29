#!/usr/bin/env bash
# Shared setup for the helper scripts.
set -euo pipefail
PROJECT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export PATH="$HOME/.local/bin:$HOME/.dotnet:$PATH"
export UNITY_NO_BANNER=1

require_unity() {
  if ! command -v unity >/dev/null; then
    echo "The Unity command line tool was not found (expected ~/.local/bin/unity)." >&2
    exit 1
  fi
  if unity terms status 2>/dev/null | grep -q "not-accepted"; then
    echo "Unity's Editor Software Terms have not been accepted yet." >&2
    echo "Read and accept them once with:   unity terms accept 6000.3.29f1" >&2
    exit 1
  fi
  if unity auth status 2>&1 | grep -qi "not signed in"; then
    echo "You are not signed in to Unity. Sign in once with:   unity auth login" >&2
    exit 1
  fi
}
