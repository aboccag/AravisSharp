#!/usr/bin/env bash
# Fails when nuget.org has a stable AravisSharp newer than the baseline of the public API check
# (PackageValidationBaselineVersion, #33). With a baseline left behind after a release, members
# added since that baseline could be removed unnoticed. The version being built is ignored, so a
# release run can be repeated after its package was published.
set -euo pipefail

if [ "$#" -ne 2 ] || [ -z "$1" ] || [ -z "$2" ]; then
    echo "::error::usage: $0 <baseline version> <version being built>" >&2
    exit 1
fi
baseline=$1
building=$2
index_url=${NUGET_INDEX_URL:-https://api.nuget.org/v3-flatcontainer/aravissharp/index.json}

index=$(curl -fsSL --retry 5 --retry-all-errors --max-time 60 "$index_url")
stable=$(jq -r '.versions[] | select(contains("-") | not)' <<<"$index")

if ! grep -qxF -- "$baseline" <<<"$stable"; then
    echo "::error::the API baseline $baseline is not a stable version on nuget.org" >&2
    exit 1
fi

latest=$(awk -v building="$building" '$0 != building' <<<"$stable" | sort -V | tail -n 1)
if [ "$latest" != "$baseline" ] && [ "$(printf '%s\n' "$baseline" "$latest" | sort -V | tail -n 1)" = "$latest" ]; then
    echo "::error::nuget.org has AravisSharp $latest but the API baseline is $baseline: set PackageValidationBaselineVersion to $latest in AravisSharp.csproj and delete AravisSharp/CompatibilitySuppressions.xml (CLAUDE.md, Public API baseline)" >&2
    exit 1
fi
echo "API baseline $baseline is the latest published version"
