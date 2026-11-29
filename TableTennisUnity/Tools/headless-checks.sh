#!/usr/bin/env bash
# Runs the engine's maths checks as a plain .NET program. Needs no Unity and no licence.
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet run --project "$PROJECT_DIR/../TestBench"
