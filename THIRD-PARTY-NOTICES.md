# Third-party notices

The AravisSharp NuGet package ships native libraries under `runtimes/{rid}/native/`.
They are not part of AravisSharp itself and remain under their own licenses. The license
texts are in the package's `licenses/` folder.

All bundled libraries are dynamically linked shared libraries, loaded at run time. Each of
them can be replaced by a compatible build, as the LGPL requires: put your own build in place
of the bundled file in the application's `runtimes/{rid}/native/` folder, or remove the
bundled files and install Aravis system-wide — the resolver tries the application's copies
first and the system search path when there are none.

## Components

| Component | License | License text | Source |
|---|---|---|---|
| Aravis | LGPL-2.1-or-later | `LGPL-2.1.txt` | <https://github.com/AravisProject/aravis> |
| GLib (glib, gobject, gio, gmodule) | LGPL-2.1-or-later | `LGPL-2.1.txt` | <https://gitlab.gnome.org/GNOME/glib> |
| libusb | LGPL-2.1-or-later | `LGPL-2.1.txt` | <https://github.com/libusb/libusb> |
| GNU gettext runtime (libintl) | LGPL-2.1-or-later | `LGPL-2.1.txt` | <https://www.gnu.org/software/gettext/> |
| GNU libiconv | LGPL-2.1-or-later | `LGPL-2.1.txt` | <https://www.gnu.org/software/libiconv/> |
| libxml2 | MIT | `libxml2.txt` | <https://gitlab.gnome.org/GNOME/libxml2> |
| libffi | MIT | `libffi.txt` | <https://github.com/libffi/libffi> |
| PCRE2 | BSD-3-Clause WITH PCRE2-exception | `pcre2.md` | <https://github.com/PCRE2Project/pcre2> |
| mingw-w64 winpthreads | MIT | `winpthreads.txt` | <https://www.mingw-w64.org/> |
| zlib | Zlib | `zlib.txt` | <https://zlib.net/> |

## Aravis is modified

The bundled Aravis is not the unmodified upstream release: it is built with the patches of
`patches/aravis/` in this repository. They change one file, `src/arvuvstream.c`, to fix defects
of the asynchronous USB3 Vision stream: an image written in the memory of a freed buffer, a
crash with an empty buffer, and a buffer lost when it is pushed back at once. They also add one
exported function, `aravissharp_patch_level`. The modified file carries a dated notice. Each
patch states its origin and is under LGPL-2.1-or-later, like the file. Report a problem with this
build to AravisSharp, not to the Aravis project.

## Exact versions and corresponding source

Aravis is built from the `aravis/` git submodule, at the commit recorded in this repository
for the package version, with the patches above applied by
`.github/scripts/prepare-aravis-source.sh`. On Linux, libxml2 is built from the release tarball pinned, with
its checksum, in `.github/scripts/build-libxml2-static.sh`. The other libraries come from the
platform's package manager at build time: MSYS2 `mingw-w64-ucrt-x86_64-*` packages on Windows,
Homebrew bottles on macOS. Every `runtimes/{rid}/native/` folder contains
`aravis-native-versions.txt`, which records the Aravis commit, its patches, the exact versions bundled
for that platform and where the source of each was obtained.

The complete corresponding source of each release is attached to that release's page on
GitHub, <https://github.com/aboccag/AravisSharp/releases>: `aravis-<version>-<commit>.tar.gz`
holds the unmodified Aravis source, `aravissharp-patches-<version>-<commit>.tar.gz` the patches,
and `native-sources-<rid>.tar` holds, for each platform, the source
of every library bundled for it — the MSYS2 source packages (upstream source, `PKGBUILD` and
patches) for `win-x64`; the upstream archive, the Homebrew formula and its patches for
`osx-arm64`; the libxml2 release tarball for the Linux platforms — with that platform's
`aravis-native-versions.txt`. The scripts that build and package the native libraries are in
`.github/` in this repository, at the release's tag. The release pipeline does not publish a
package whose sources could not all be attached.

## Files per platform

Linux ships `libaravis-0.8.so.0` alone, with libxml2 linked into it statically and its
symbols hidden: distributions disagree on libxml2's soname. GLib and libusb come from the
distribution (`libglib2.0-0`, `libusb-1.0-0`): bundling a second GLib into a process that
may also load the system one — through GStreamer or GTK, for example — puts two GObject type
systems in the same process.

| Platform | Files |
|---|---|
| `win-x64` | `libaravis-0.8-0.dll`, `libglib-2.0-0.dll`, `libgobject-2.0-0.dll`, `libgio-2.0-0.dll`, `libgmodule-2.0-0.dll`, `libusb-1.0.dll`, `libintl-8.dll`, `libiconv-2.dll`, `libxml2-16.dll`, `libffi-8.dll`, `libpcre2-8-0.dll`, `zlib1.dll`, `libz-1.dll` |
| `osx-arm64` | `libaravis-0.8.0.dylib`, `libglib-2.0.0.dylib`, `libgobject-2.0.0.dylib`, `libgio-2.0.0.dylib`, `libgmodule-2.0.0.dylib`, `libusb-1.0.0.dylib`, `libintl.8.dylib`, `libxml2.16.dylib`, `libpcre2-8.0.dylib` |
| `linux-x64`, `linux-arm64` | `libaravis-0.8.so.0` (includes libxml2) |

The CI refuses to pack a native file that is not listed in this table, so a new transitive
dependency cannot ship without its license being reviewed first.
