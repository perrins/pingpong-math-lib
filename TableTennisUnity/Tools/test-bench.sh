#!/usr/bin/env bash
# Builds the test bench as a standalone app (only when the scripts have changed)
# and runs it. The Unity editor window is never opened.
#   --rebuild      force a rebuild
#   --build-only   build but do not launch
# Any other arguments are passed to the app.
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

APP="$PROJECT_DIR/Builds/TestBench/TableTennisTestBench.x86_64"
REBUILD=0; LAUNCH=1; APP_ARGS=()
for arg in "$@"; do
  case "$arg" in
    --rebuild) REBUILD=1 ;;
    --build-only) LAUNCH=0 ;;
    *) APP_ARGS+=("$arg") ;;
  esac
done

if [ ! -x "$APP" ] || [ -n "$(find "$PROJECT_DIR/Assets" "$PROJECT_DIR/Packages/manifest.json" -newer "$APP" -type f ! -name '*.meta' -print -quit)" ]; then
  REBUILD=1
fi

if [ "$REBUILD" = 1 ]; then
  require_unity
  if pgrep -f "Editor/Unity .*-projectpath $PROJECT_DIR( |\$)" >/dev/null; then
    echo "The Unity editor has this project open. Close it, then run this again." >&2
    exit 1
  fi
  VERSION="$(sed -n 's/^m_EditorVersion: //p' "$PROJECT_DIR/ProjectSettings/ProjectVersion.txt")"
  EDITOR="$HOME/Unity/Hub/Editor/$VERSION/Editor/Unity"
  LOG="$PROJECT_DIR/Logs/test-bench-build.log"
  mkdir -p "$PROJECT_DIR/Logs"
  echo "Building the test bench (about a minute)..."
  if ! "$EDITOR" -batchmode -quit -projectPath "$PROJECT_DIR" -buildTarget StandaloneLinux64 \
        -executeMethod TableTennisPhysics.Editor.TestBenchBuilder.Build -logFile "$LOG"; then
    echo "Build failed. Errors from $LOG:" >&2
    grep -E "error CS|Build failed|Error building|BuildFailedException" "$LOG" | sort -u | head -20 >&2 || true
    exit 1
  fi
  touch "$APP"
  echo "Built $APP"
fi

if [ "$LAUNCH" = 1 ]; then
  echo "Starting the test bench..."
  exec "$APP" -screen-fullscreen 0 "${APP_ARGS[@]}"
fi
