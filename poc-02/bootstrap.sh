#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
test "$(dotnet --version)" = 10.0.100
npm ci --ignore-scripts --no-audit --no-fund
args=()
if [[ -n "${POC_FEED:-}" ]]; then args+=(--source "$POC_FEED"); fi
dotnet tool install ArchLinterNet.Cli --version 0.10.1 --tool-path .tools "${args[@]}"
dotnet restore archunit/Bench.csproj --locked-mode "${args[@]}"
dotnet build archunit/Bench.csproj --no-restore -m:1 -c Release -p:UseSharedCompilation=false
