#!/usr/bin/env bash
# Fails when the packed AravisSharp .nupkg declares a NuGet dependency. The package has none
# (#26): imaging libraries are samples in AravisSharp.Examples, chosen by the application.
# The empty <group targetFramework="..."/> elements that dotnet pack writes for each target
# framework are allowed; any <dependency> element, in a group or not, is not.
set -euo pipefail

if [ "$#" -ne 1 ]; then
    echo "::error::usage: $0 <package.nupkg> (exactly one package, got $#)" >&2
    exit 1
fi
nupkg=$1
[ -f "$nupkg" ] || { echo "::error::$nupkg is missing" >&2; exit 1; }

# The .nuspec sits at the root of the archive.
nuspec_name=$(unzip -Z1 "$nupkg" | grep -E '^[^/]+\.nuspec$' || true)
if [ "$(grep -c . <<<"$nuspec_name")" -ne 1 ]; then
    echo "::error::$nupkg holds no single .nuspec at its root" >&2
    exit 1
fi
# On one line, so an element split over several lines is still caught.
nuspec=$(unzip -p "$nupkg" "$nuspec_name" | tr '\r\n' '  ')

# Any <dependency> element: with or without attributes, prefixed or not, in any case.
offenders=$(grep -oiE '<([A-Za-z0-9_]+:)?dependency([[:space:]/>][^>]*)?>' <<<"$nuspec" || true)
if [ -n "$offenders" ]; then
    echo "::error::$(basename "$nupkg") declares NuGet dependencies; AravisSharp must have none (#26):" >&2
    while IFS= read -r line; do
        id=$(sed -nE 's/.*[[:space:]]id="([^"]*)".*/\1/p' <<<"$line")
        version=$(sed -nE 's/.*[[:space:]]version="([^"]*)".*/\1/p' <<<"$line")
        echo "::error::  dependency ${id:-?} ${version}" >&2
    done <<<"$offenders"
    echo "Remove the PackageReference from AravisSharp/AravisSharp.csproj. PrivateAssets=\"all\" only suits an analyzer or build tool: on a runtime dependency it leaves consumers without the assembly." >&2
    exit 1
fi

echo "$(basename "$nupkg"): no NuGet dependency"
