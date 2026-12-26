#!/usr/bin/env bash
# Runs the USB3 stream of a shipped libaravis on an emulated camera (#39): no runner has a USB3
# camera, so nothing else runs the code that patches/aravis/ changes.
#
# usage: run.sh <folder of the patched libaravis-0.8.so.0> [<work folder>]
#
# Every case must pass with that library. Every case that shows a defect must fail with an
# unpatched one, or the case proves nothing. The unpatched one is built here from aravis/, for
# this comparison only: it is never installed nor uploaded.
set -euo pipefail

patched=$(cd "${1:?usage: run.sh <folder of libaravis-0.8.so.0> [<work folder>]}" && pwd)
work=${2:-_usb3-emulator}
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
fail() { echo "::error::$*" >&2; exit 1; }

[ -f "$patched/libaravis-0.8.so.0" ] || fail "no libaravis-0.8.so.0 in $patched"
mkdir -p "$work"
work=$(cd "$work" && pwd)

echo "== Building an unpatched Aravis to compare with =="
[ -f "$work/build/build.ninja" ] || meson setup "$work/build" aravis --buildtype=release -Dviewer=disabled \
    -Dtests=false -Ddocumentation=disabled -Dintrospection=disabled -Dgst-plugin=disabled > "$work/meson.log" \
    || { cat "$work/meson.log" >&2; exit 1; }
ninja -C "$work/build" > "$work/ninja.log" || { cat "$work/ninja.log" >&2; exit 1; }
unpatched="$work/build/src"

# shellcheck disable=SC2046  # lists of options
gcc -O1 -Wall -Wextra -Werror -shared -fPIC -o "$work/u3v-emulator.so" "$here/u3v-emulator.c" \
    $(pkg-config --cflags libusb-1.0) -lpthread
# shellcheck disable=SC2046
gcc -O1 -Wall -Wextra -Werror -o "$work/stream-check" "$here/stream-check.c" -Iaravis/src -I"$unpatched" \
    -L"$unpatched" $(pkg-config --cflags --libs gio-2.0 gobject-2.0 glib-2.0) -laravis-0.8 -ldl

# <folder of libaravis> <payload> <case> [late]. The memory limit stops an unpatched library, which can take it all.
run() {
    (
        ulimit -v 4000000 -c 0
        export U3V_XML="$here/camera.xml" U3V_PAYLOAD=$2 LD_LIBRARY_PATH=$1
        [ -z "${4:-}" ] || export U3V_LATE_PAYLOAD=1
        LD_PRELOAD="$work/u3v-emulator.so" timeout -s KILL 30 "$work/stream-check" "$3"
    )
}

bad=0
# An empty buffer is only fatal when the transfers are not 1 MiB long, hence the smaller payload.
# The last case is the only one for the wait of 0003-uvstream-replaced-buffer.patch.
cases=("5013504 same" "5013504 replace" "5013504 smaller" "5013504 resize"
       "480000 empty" "480000 emptied" "5013504 repush" "5013504 smaller late")

echo "== Patched library: every case must pass =="
for c in "${cases[@]}"; do
    # shellcheck disable=SC2086  # a list of arguments
    run "$patched" $c || { echo "::error::'$c' fails with the patched library" >&2; bad=1; }
done

echo "== Unpatched library: only 'same' may pass =="
for c in "${cases[@]}"; do
    status=0
    # shellcheck disable=SC2086
    run "$unpatched" $c > "$work/out.txt" 2>&1 || status=$?
    tail -n 1 "$work/out.txt"
    case "$c" in
        *" same") [ "$status" -eq 0 ] || { echo "::error::'$c' fails with the unpatched library: the emulator is wrong" >&2; bad=1; } ;;
        *) [ "$status" -ne 0 ] && [ "$status" -ne 2 ] || { echo "::error::'$c' does not show its defect with the unpatched library (exit $status)" >&2; bad=1; } ;;
    esac
done
[ "$bad" -eq 0 ] && echo "the shipped library passes every case, and each defect shows without the patches"
exit "$bad"
