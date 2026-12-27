#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
[[ "$(uname -sm)" == "Linux x86_64" ]] || { echo "Requires Linux x86_64" >&2; exit 2; }
mkdir -p .work
tmp=$(mktemp .work/plugin.XXXXXX)
trap 'rm -f "$tmp"' EXIT
curl --fail --location --silent --show-error --retry 2 --proto '=https' --proto-redir '=https' \
  https://github.com/grpc/grpc-web/releases/download/1.5.0/protoc-gen-grpc-web-1.5.0-linux-x86_64 -o "$tmp"
echo "2e6e074497b221045a14d5a54e9fc910945bfdd1198b12b9fc23686a95671d64  $tmp" | sha256sum --check
chmod 755 "$tmp"
mv "$tmp" .work/protoc-gen-grpc-web
