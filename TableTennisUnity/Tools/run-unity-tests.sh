#!/usr/bin/env bash
# Runs the Play Mode tests in Unity without opening the editor window.
# Close the Unity editor first if it has this project open.
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"
require_unity
unity test "$PROJECT_DIR" --mode PlayMode -o "$PROJECT_DIR/test-results.xml" "$@"
