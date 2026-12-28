#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
mkdir -p "$1"
out=$(cd "$1" && pwd)
cp "$root"/src/product/vscode/{README.md,package.json,extension.js,cli.js} "$stage/"
cp "$root/LICENSE" "$root/src/product/schemas/architecture.v1.schema.json" "$stage/"
cd "$stage"
"$root/tests/product/vscode/node_modules/.bin/vsce" package --no-dependencies --out "$out/ch-architecture.vsix"
