#!/usr/bin/env bash
# Fails unless AravisSharp/<version> is the only NuGet package in the package-smoke app's
# deps.json. The smoke app references AravisSharp and nothing else, so any other package
# (SixLabors, OpenCvSharp, or anything transitive) came in through AravisSharp (#26, #27).
set -euo pipefail

if [ "$#" -ne 2 ]; then
    echo "::error::usage: $0 <app.deps.json> <AravisSharp version>" >&2
    exit 1
fi
deps=$1
version=$2
[ -f "$deps" ] || { echo "::error::$deps is missing" >&2; exit 1; }
command -v jq >/dev/null || { echo "::error::jq is required to read $deps" >&2; exit 1; }

packages=$(jq -r '.libraries | to_entries[] | select(.value.type == "package") | .key' "$deps" | tr -d '\r' | sort)
expected="AravisSharp/$version"
if [ "$packages" != "$expected" ]; then
    echo "::error::$deps: expected the single package $expected, found:" >&2
    echo "${packages:-(none)}" | sed 's/^/  /' >&2
    exit 1
fi

echo "$deps: $expected is the only package"
