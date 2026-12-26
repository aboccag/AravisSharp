#!/usr/bin/env bash
# Fails unless every platform's libaravis was built with exactly the patches of patches/aravis/.
#
# usage: verify-aravis-patches.sh <native artifacts dir>
#
# Compares the "Patch <file> sha256=<hex>" lines of each
# <native dir>/native-<rid>/aravis-native-versions.txt, written from what was applied
# (prepare-aravis-source.sh), with the files of this checkout.
set -euo pipefail

native=${1:?usage: verify-aravis-patches.sh <native artifacts dir>}
fail() { echo "::error::$*" >&2; exit 1; }

expected=
for patch in patches/aravis/*.patch; do
    [ -f "$patch" ] || fail "no patch in patches/aravis/"
    sha=$(sha256sum < "$patch")
    expected+="Patch ${patch##*/} sha256=${sha%% *}"$'\n'
done

for rid in linux-x64 linux-arm64 osx-arm64 win-x64; do
    versions="$native/native-$rid/aravis-native-versions.txt"
    [ -f "$versions" ] || fail "no $versions"
    recorded=$(awk '/^Patch / { sub(/\r$/, ""); print }' "$versions")
    if [ "$recorded" != "${expected%$'\n'}" ]; then
        diff <(echo "${expected%$'\n'}") <(echo "$recorded") >&2 || true
        fail "$rid was not built with the patches of patches/aravis/"
    fi
done
echo "all platforms were built with:"
printf '%s' "$expected"
