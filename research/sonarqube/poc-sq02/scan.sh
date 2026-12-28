#!/usr/bin/env bash
set -euo pipefail
: "${SONAR_HOST_URL:?Set a dedicated test URL}" "${SONAR_TOKEN:?Set token}" "${SQ_KEY:?Set a disposable project key}"
cd "$(dirname "$0")"
mkdir -p .work
stage=$(mktemp -d "$PWD/.work/scan.XXXXXXXX")
mkdir "$stage/Demo"
cp ../../fcis/poc-05/Demo/Directory.Build.props "$stage/Demo/"
for project in Core Pricing Rules Vendor; do
  mkdir "$stage/Demo/$project"
  cp ../../fcis/poc-05/Demo/"$project"/*.{cs,csproj} "$stage/Demo/$project/"
done
python3 export.py --root "$stage/Demo" > "$stage/report.json"
cmp results/report.json "$stage/report.json"
cd "$stage/Demo"
target=Core/Core.csproj
case "${1:-single}" in
  single)
    printf '%s\n' '<Project Sdk="Microsoft.NET.Sdk" />' > Combined.csproj
    target=Combined.csproj
    ;;
  absolute)
    python3 - "$stage/report.json" <<'PYTHON'
from pathlib import Path
import json,sys
path=Path(sys.argv[1])
report=json.loads(path.read_text())
for issue in report["issues"]:
    for loc in [issue["primaryLocation"],*issue["secondaryLocations"]]:
        loc["filePath"]=str(Path.cwd()/loc["filePath"])
path.write_text(json.dumps(report))
PYTHON
    ;;
  relative) ;;
  *) exit 2 ;;
esac
dotnet-sonarscanner begin "/k:$SQ_KEY" "/d:sonar.host.url=$SONAR_HOST_URL" \
  "/d:sonar.token=$SONAR_TOKEN" /d:sonar.scm.disabled=true \
  /d:sonar.scanner.skipJreProvisioning=true /d:sonar.scanner.scanAll=false \
  "/d:sonar.projectBaseDir=$PWD" "/d:sonar.externalIssuesReportPaths=$stage/report.json"
dotnet build "$target" --no-incremental -m:1 -p:RestoreSources="$PWD"
dotnet-sonarscanner end "/d:sonar.token=$SONAR_TOKEN"
cd "$stage/../.."
python3 collect.py "$stage" > "$stage/readback.json"
cp "$stage/readback.json" ".work/${1:-single}.json"
python3 compare.py ".work/${1:-single}.json"
