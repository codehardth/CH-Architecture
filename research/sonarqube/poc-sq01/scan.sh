#!/usr/bin/env bash
set -euo pipefail
: "${SONAR_HOST_URL:?Set a dedicated test server URL}" "${SONAR_TOKEN:?Set token}" "${SQ_KEY:?Set a disposable project key}"
cd .work/src
dotnet-sonarscanner begin "/k:$SQ_KEY" "/d:sonar.host.url=$SONAR_HOST_URL" \
  "/d:sonar.token=$SONAR_TOKEN" /d:sonar.scm.disabled=true \
  /d:sonar.scanner.skipJreProvisioning=true /d:sonar.scanner.scanAll=true \
  /d:sonar.exclusions='**/node_modules/**,**/bin/**,**/obj/**' \
  "/d:sonar.nodejs.executable=$(command -v node)" \
  /d:sonar.typescript.tsconfigPaths=ts/tsconfig.json,modules/tsconfig.json
dotnet build Probes.csproj --no-incremental
dotnet-sonarscanner end "/d:sonar.token=$SONAR_TOKEN"
