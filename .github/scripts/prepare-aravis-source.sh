#!/usr/bin/env bash
# Writes _aravis-src/: the Aravis source of the submodule's commit with patches/aravis/*.patch
# applied in name order. Every build of a libaravis that ships compiles that folder. aravis/
# itself is never changed.
#
# There is no option to skip the patches: without them, the package would ship a library that
# writes USB3 images in freed memory (#38, #39). Any patch that does not apply without fuzz, or that
# changes nothing, stops the build. After an update of the submodule, that means: read the
# patch again, then refresh it or remove it (its header says when).
#
# _aravis-src/aravissharp-patches.txt lists what was applied, one "Patch <file> sha256=<hex>"
# per line, for record-native-versions.sh.
set -euo pipefail

fail() { echo "::error::$*" >&2; exit 1; }

root=$(pwd)
src="$root/_aravis-src"
[ -f aravis/meson.build ] || fail "the aravis/ submodule is empty; run: git submodule update --init"

shopt -s nullglob
patches=("$root"/patches/aravis/*.patch)
shopt -u nullglob
[ "${#patches[@]}" -gt 0 ] || fail "no patch in patches/aravis/"

# macOS has shasum, not always sha256sum.
if command -v sha256sum >/dev/null; then sha256() { sha256sum "$@"; }; else sha256() { shasum -a 256 "$@"; }; fi

# Digest of the whole tree: git apply can succeed without changing anything.
tree_digest() { (cd "$src" && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 cat | sha256); }

rm -rf "$src"
mkdir "$src"
# From the commit, not the checkout, so no local change gets in. autocrlf: on Windows, git
# archive would convert the line endings, and no patch would apply. safe.directory: in a
# container or under MSYS2, the checkout belongs to another user. tar -m: with the date of the
# commit, a build tree left by an older commit would keep its objects.
commit=$(git -c safe.directory='*' -C aravis rev-parse HEAD)
git -c safe.directory='*' -c core.autocrlf=false -C aravis archive --format=tar "$commit" | tar -xmf - -C "$src"

# Inside a repository, git apply silently ignores a path outside the current folder of that
# repository, and exits with 0. The ceiling hides the repository; it must be an absolute path.
export GIT_CEILING_DIRECTORIES="$root"
list=$(mktemp)
trap 'rm -f "$list"' EXIT
before=$(tree_digest)
for patch in "${patches[@]}"; do
    name=${patch##*/}
    (cd "$src" && git apply --whitespace=nowarn "$patch") || fail "$name does not apply to aravis $commit"
    after=$(tree_digest)
    [ "$after" != "$before" ] || fail "$name changed nothing"
    before=$after
    sha=$(sha256 < "$patch")
    echo "Patch $name sha256=${sha%% *}" >> "$list"
done

grep -r --include='*.c' 'aravissharp_patch_level (void)' "$src/src" >/dev/null \
    || fail "no patch defines aravissharp_patch_level, which the checks of the package need"

cp "$list" "$src/aravissharp-patches.txt"
cat "$src/aravissharp-patches.txt"
