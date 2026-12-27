#!/usr/bin/env bash
set -euo pipefail
: "${SONAR_HOST_URL:?}" "${SONAR_TOKEN:?}" "${SQ_KEY:?}"
stage=$1
cd "$stage/Demo"
args=()
if [[ -f "$stage/report.json" ]]; then
  args+=("/d:sonar.externalIssuesReportPaths=$stage/report.json")
fi
dotnet-sonarscanner begin "/k:$SQ_KEY" "/d:sonar.host.url=$SONAR_HOST_URL" \
  "/d:sonar.token=$SONAR_TOKEN" /d:sonar.scm.disabled=true \
  /d:sonar.scanner.skipJreProvisioning=true /d:sonar.scanner.scanAll=false \
  "/d:sonar.projectBaseDir=$PWD" "${args[@]}"
dotnet build Combined.csproj --no-incremental -m:1 -p:RestoreSources="$PWD"
dotnet-sonarscanner end "/d:sonar.token=$SONAR_TOKEN"
