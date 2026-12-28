#!/usr/bin/env bash
# From the POC directory, after a Release build. Optional first argument is a cached distribution.
set -euo pipefail
umask 077
version=26.8.4
checksum=2668ac3b86df262d3ee1356ab90610606d2648ef7f0cce7b718d62be52e9f9cd
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
if [[ $# -eq 0 ]]; then
    curl --fail --silent --show-error --location --retry 2 --max-time 240 \
        "https://github.com/keycloak/keycloak/releases/download/$version/keycloak-$version.tar.gz" \
        -o "$work/keycloak.tar.gz"
else
    cp -- "$1" "$work/keycloak.tar.gz"
fi
echo "$checksum  $work/keycloak.tar.gz" | sha256sum --check --status
tar -xzf "$work/keycloak.tar.gz" -C "$work"
mkdir "$work/export"
# A clean environment and fresh distribution keep the experiment off any configured database.
function offline_keycloak() {
    env -i PATH="$PATH" HOME="$work" JAVA_OPTS_APPEND="-XX:ActiveProcessorCount=3 -Xmx768m" \
        "$work/keycloak-$version/bin/kc.sh" "$@" > "$work/keycloak.log" 2>&1 || {
        echo "Keycloak $1 failed in the disposable realm" >&2
        return 1
    }
}
offline_keycloak import --file "$PWD/fixtures/realm.json" --override false
offline_keycloak export --dir "$work/export" --realm ch-disc03 --users skip
dotnet bin/Release/net10.0/Disc03.dll --verify-export < "$work/export/ch-disc03-realm.json" > "$work/summary.json"
diff -u results/keycloak.json "$work/summary.json"
echo "Verified Keycloak $version application inventory and realm summary."
