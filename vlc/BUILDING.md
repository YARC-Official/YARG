# Building the VLC video backend

The VLC video path is built from two upstream projects:

- `vlc-unity/` — native renderer plugin (`libVLCUnityPlugin` /
  `VLCUnityPlugin`), built with meson
- `LibVLCSharp/` — managed C# binding (`LibVLCSharp.dll`), built with dotnet

These are **not** submodules; `vlc/build.sh` shallow-clones both, builds the
assets and imports them into the Unity project (see *Updating the assets*
below). The checkouts are gitignored. The commits they were built from are
recorded in `vlc/BUILT_WITH`.

The built artifacts are committed to the repo so a plain checkout works without
any build tooling:

- `Assets/Plugins/vlc/Linux/x86_64/libVLCUnityPlugin.so`
- `Assets/Plugins/vlc/Mac/libVLCUnityPlugin.dylib` (universal: arm64 + x86_64)
- `Assets/Plugins/vlc/Windows/x86_64/VLCUnityPlugin.dll`
- `Assets/Plugins/vlc/LibVLCSharp.dll`

Game code touching LibVLCSharp/VLCUnity is behind `VLC_SUPPORTED`
(`UNITY_EDITOR_*` / `UNITY_STANDALONE_*` for Linux, macOS and Windows in
`YargVideoPlayer.cs`). On other platforms the plugins are excluded in their
`.meta` import settings and the game falls back to Unity's built-in video
player.

`vlc/build.sh` always builds `LibVLCSharp.dll` plus the **host** native plugin
(Linux `.so` or universal macOS `.dylib`). The Windows `.dll` is cross-built
with mingw-w64 whenever `x86_64-w64-mingw32-g++` is on `PATH`.

All meson invocations pass `-Dwatermark=false`. Do **not** pass
`-Dwatermark=true` — that is the Videolabs trial build (watermark + 60s
playback limit).

## Prerequisites

- .NET SDK (for LibVLCSharp)
- meson + ninja (for vlc-unity)
- curl

### Linux

- squashfs-tools (`unsquashfs`)
- `7z`/`7zz` (p7zip), or `bsdtar` (libarchive), to read the win64 nightly's `.7z`
- gl, egl, x11, gbm and libdrm development files (vlc-unity's renderers)

VideoLAN publishes no Linux libVLC SDK. Its only Linux nightly is a daily snap
(`artifacts.videolan.org/vlc/nightly-snap/`) that ships `libvlc`, `libvlccore`
and a `libvlc.pc`, but an empty `include/`. So `vlc/build.sh` downloads the
snap pinned by `LINUX_SNAP_URL` into `vlc/sdk/` and extracts only libvlc and
libvlccore. It takes libvlc's headers from the win64 SDK of the same commit;
they don't vary by platform. It then writes its own
`vlc/sdk/linux-x86_64/lib/pkgconfig/libvlc.pc` pointing at both. No libVLC
install or build is needed.

### macOS

- Xcode Command Line Tools (`clang`, `lipo`, `install_name_tool`)
- pkg-config (Homebrew: `brew install meson ninja pkgconf`)

The VLC 4 macOS SDKs (arm64 and x86_64 nightlies) are downloaded automatically
by `vlc/build.sh` into `vlc/sdk/` (gitignored). The plugin is linked against
those SDKs; libvlc itself is **not** shipped — at runtime the dylib looks for
`@rpath/libvlc.dylib` next to itself (`@loader_path`).

### Windows (cross, mingw-w64)

From Linux or macOS:

```sh
# macOS
brew install mingw-w64
# Debian/Ubuntu
sudo apt install mingw-w64 p7zip-full
```

`vlc/build.sh` then downloads the matching VLC 4 win64 nightly (`sdk/` inside
the archive) and meson-cross-compiles `VLCUnityPlugin.dll`. GNU ld does not
accept vlc-unity's LLVM `-Wl,-pdb=` flag; the script strips that from the
checkout before configuring. winpthread is linked statically so the DLL only
needs `libvlc.dll` + system libraries (`d3d11`, UCRT) at runtime.

libvlc itself is **not** shipped; Unity DllImport is `VLCUnityPlugin`.

## LibVLCSharp.dll

From this directory (`vlc/`):

```sh
dotnet build LibVLCSharp/src/LibVLCSharp/LibVLCSharp.csproj -c Release \
    -p:DefineConstants="UNITY DESKTOP" -f netstandard2.1 \
    -p:TargetFrameworks=netstandard2.1 -o .
```

This produces `LibVLCSharp.dll` next to the command output, which is then
copied to `Assets/Plugins/vlc/LibVLCSharp.dll`.

Note the `UNITY DESKTOP` define constant (space-separated) — it selects the
desktop-specific code paths in LibVLCSharp.

## libVLCUnityPlugin.so (Linux)

The native plugin is built with meson against the nightly snap's libvlc (see
*Prerequisites › Linux*). After `vlc/build.sh` has fetched it:

```sh
cd vlc-unity

PKG_CONFIG_PATH=$(pwd)/../sdk/linux-x86_64/lib/pkgconfig \
    meson setup build_linux_x86_64 --buildtype release \
    -Dfatal_warnings=false -Dwatermark=false
ninja -C build_linux_x86_64

strip --strip-unneeded \
    build_linux_x86_64/PluginSource/libVLCUnityPlugin.so
```

Copy the resulting `libVLCUnityPlugin.so` to
`Assets/Plugins/vlc/Linux/x86_64/libVLCUnityPlugin.so`.

At runtime Unity loads it by name (`libVLCUnityPlugin`); standalone builds
flatten plugins into `<app>_Data/Plugins/`, while in the editor the plugin is
picked up from the `Assets/Plugins/vlc/Linux/x86_64` tree. The
`VLC_PLUGIN_PATH` environment variable (pointing at the libVLC plugin
directory) is set automatically by `OnLoad.cs` before anything is loaded.

## libVLCUnityPlugin.dylib (macOS)

Built twice (native host arch + the other arch via a meson cross file with
`clang -arch`) against the matching VLC 4 macOS SDK, then combined with
`lipo`. See `vlc/build.sh` (`build_plugin_macos`). Copy the result to
`Assets/Plugins/vlc/Mac/libVLCUnityPlugin.dylib`. The `.meta` enables it for
OSX Universal with CPU `AnyCPU`.

## VLCUnityPlugin.dll (Windows x86_64)

Cross-compiled with mingw-w64 against the win64 SDK nightly:

```sh
# After the SDK is extracted to vlc/sdk/win64 and libvlc.pc prefix= is patched:

cd vlc-unity

PKG_CONFIG_LIBDIR=$PWD/../sdk/win64/lib/pkgconfig \
    meson setup build_windows --buildtype release \
    -Dfatal_warnings=false -Dwatermark=false \
    --cross-file ../sdk/windows-x86_64.cross.ini
ninja -C build_windows

x86_64-w64-mingw32-strip --strip-unneeded \
    build_windows/PluginSource/libVLCUnityPlugin.dll
# MinGW emits libVLCUnityPlugin.dll; Unity DllImport is VLCUnityPlugin
cp build_windows/PluginSource/libVLCUnityPlugin.dll VLCUnityPlugin.dll
```

Copy to `Assets/Plugins/vlc/Windows/x86_64/VLCUnityPlugin.dll`. Graphics API is
Direct3D 11 (Unity's default on Windows).

## Updating the assets

Everything above is automated by `vlc/build.sh`, which:

1. Shallow-clones (depth 1) `LibVLCSharp` and `vlc-unity` into this
   directory at the commits pinned at the top of the script
   (`LIBVLCSHARP_COMMIT`, `VLC_UNITY_COMMIT`). The LibVLCSharp pin must be on
   `master`: the default `3.x` branch has a restructured
   `LibVLCSharp.Shared.*` namespace that doesn't compile against vlc-unity.
   Move the pins and the SDK nightlies together; see the comment there for
   the export check against a new libvlc.
2. Builds `LibVLCSharp.dll` and the host native plugin, plus the Windows
   plugin when mingw-w64 is installed. SDK nightlies are downloaded into
   `vlc/sdk/` as needed.
3. Copies the binaries to `Assets/Plugins/vlc/` and mirrors
   `vlc-unity/Assets/VLCUnity/Internal` (+ asmdef) into `Assets/VLCUnity/`
4. Re-applies `vlc/patches/*.patch` onto the imported C# sources. Those
   patches are the YARG fixes (tolerate a missing native plugin, and a
   missing `libvlc_unity_has_retired_renderers` export; decode in software
   with `--no-hw-dec` on Linux + NVIDIA, whose nvdec interop freezes on
   the first frame outside VLC's own window) and must be kept when upstream
   moves. A YARG change to `Assets/VLCUnity/` that isn't in a patch is lost
   on the next import.
5. Writes the used commits to `vlc/BUILT_WITH` (including
   `libvlc-macos-sdk=` / `libvlc-win64-sdk=` / `libvlc-linux-snap=` when
   those plugins were built)
6. Stages and commits everything as `Updating vlc assets`, with the exact
   hashes and a changelog against the previously built commits
   (obtained by comparing against `vlc/BUILT_WITH`)

The Linux `.so` is only rebuilt when the script runs on Linux. A macOS or
Windows host leaves `Assets/Plugins/vlc/Linux/` untouched.

```sh
./vlc/build.sh           # build + import + commit
./vlc/build.sh --no-commit  # build + import, leave changes staged
```

The script does not build libVLC itself. Every plugin links against nightlies
of one libVLC commit, `VLC_SDK_COMMIT`: the macOS and win64 SDKs, and on Linux
the nightly snap plus the win64 SDK's headers. The script refuses to run if
any pinned URL is from another commit. To move to a newer nightly, pick one
date whose `nightly-snap`, `nightly-macos-arm64`, `nightly-macos-x86_64` and
`nightly-win64` folders all carry the same commit, and update all five URLs
together. Runtime still needs libvlc 4 next to the plugin (or on the system
library path).

## Testing in the macOS Editor

libVLC isn't shipped, so the Editor plays VLC video only from a local copy of
the pinned macOS SDK (`vlc/sdk/macos-arm64` after `vlc/build.sh`, or the
nightly's `vlc-macos-sdk-*` download). `.gitignore` keeps these copies out of
commits.

```sh
SDK=vlc/sdk/macos-arm64
cp -L "$SDK"/lib/libvlc.dylib "$SDK"/lib/libvlccore.dylib Assets/Plugins/vlc/Mac/
mkdir -p Assets/VLCUnity/Plugins/macOS/ARM64/vlc
cp -R "$SDK"/lib/vlc/plugins Assets/VLCUnity/Plugins/macOS/ARM64/vlc/
./vlc/unquarantine.sh
```

In the Inspector, both dylibs must be enabled for the Editor (OS: OSX) and
macOS. Without the modules folder, libVLC finds no demuxer or decoder and YARG
falls back to Unity's player. Restart the Editor after changing any of these
files: native libraries stay loaded across Play sessions.

## Using a libVLC 4 nightly (players and the Editor)

YARG doesn't ship libVLC. Without it, videos play through Unity's built-in
player, which can't decode many codecs (AV1, for one). Nightlies are at
`https://artifacts.videolan.org/vlc/` (`nightly-snap`, `nightly-macos-arm64`,
`nightly-macos-x86_64`, `nightly-win64`; pick a recent date folder).

YARG uses the first libVLC 4 it finds, in this order:

1. **The drop-in folder**, `vlc/` in this build's data folder. Create it if
   needed. Each kind of build has its own: `dev/` (the Editor and dev builds),
   `testing/`, `nightly/` or `release/`, or the `-persistent-data-path`
   override. So a release build reads:
   - Linux: `~/.config/unity3d/YARC/YARG/release/vlc/`. Put the nightly
     `.snap` (`vlc_4.0.0-dev-*_amd64.snap`) here.
   - macOS: `~/Library/Application Support/YARC/YARG/release/vlc/`. Open the
     nightly `.dmg` and drag `VLC.app` here.
   - Windows: `%USERPROFILE%\AppData\LocalLow\YARC\YARG\release\vlc\`. Put the
     nightly `.zip` (`vlc-4.0.0-dev-win64-*.zip`) here.

   An already-extracted folder works too, and wins over an archive. Symlinks
   work on every platform, as do Finder aliases on macOS and shortcuts
   (`.lnk`) on Windows, so one VLC can serve several builds. Archives are
   extracted once into `vlc/.cache/`, and again if the file is replaced. The
   newest one is used; if it's broken or holds no libVLC 4, YARG skips it from
   then on and uses the next newest, or the previous extraction, which is
   removed only after a new one succeeds. This folder overrides everything
   below, including a libVLC 4 on Linux's library search path.
2. **A normal install of a VLC 4 nightly** (macOS and Windows):
   `/Applications/VLC.app` or `~/Applications/VLC.app`;
   `%ProgramFiles%\VideoLAN\VLC` (the nightly `.exe`/`.msi` installer). VLC 3
   installs are skipped. On Linux, a libVLC 4 already on the library search
   path is used as is.

On macOS and Windows, a libVLC 4 that fails to load is skipped for the next one
in that order.

On Linux, extracting a snap needs `unsquashfs` (the `squashfs-tools`
package), about 630 MB of space, and a glibc of at least 2.39 (the snap
targets Ubuntu 24.04). The player then restarts itself with the libraries on
the library path; the run before the restart ends up in `Player-prev.log`.
macOS and Windows load the libraries without a restart.

`Player.log` (the Editor's `Editor.log`) shows what happened:

- `[VlcLibraryLoader] Using libVLC from …, plugins from …` and later
  `[YargVideoPlayer] VLC initialized successfully`: working.
- `[VlcLibraryLoader] Using Unity's video player: …`: the reason and its fix.
  It lists every place searched, VLC 3 installs skipped, broken links, and why
  a library failed to load: macOS quarantine (with the `xattr` command to
  clear it), App Translocation, a wrong CPU architecture, a missing DLL, or a
  glibc that's too old.
- `[YargVideoPlayer] Unity's video player can't play '…'`: logged once per
  session, for the first video that neither VLC nor Unity's player can play.
  It says why VLC isn't playing it and, for this OS, which nightly to download
  (`nightly-macos-arm64`/`-x86_64`, `nightly-win64`, `nightly-snap`), what to
  put where in this build's drop-in folder.
- `VLC failed to open the video, falling back to Unity VideoPlayer`: the
  nightly's API doesn't match this YARG build's `LibVLCSharp.dll` (see below).
  Try a nightly from closer to the build's `vlc/BUILT_WITH` date.

**The Editor** uses the `dev/vlc/` folder and loads on every Play. Native
libraries stay loaded until the Editor quits, so restart it after changing
which VLC it should use. The Linux Editor can't restart itself onto the
library path: it extracts the snap, then logs the exact
`LD_LIBRARY_PATH=… <editor> -projectPath …` command to start the Editor with.
The Unity Hub Flatpak Editor can't load the snap at all.

A player or Editor started from an Editor that has already loaded libVLC (Build
And Run, for one) assumes it's loaded there too, and plays videos with Unity's
player. Start it outside the Editor to use VLC.

`Assets/Script/Gameplay/VlcLibraryLoader.cs` is the entry point: it picks a
libVLC and creates `LibVLC`. The rest is in `Assets/Script/Gameplay/VlcLoading/`:
`VlcInstallFinder` searches, `VlcArchiveCache` extracts archives, and one
`IVlcPlatform` per OS (`VlcLinuxPlatform`, `VlcMacPlatform`,
`VlcWindowsPlatform`) supplies its locations, file checks, link resolution and
loading. macOS and Windows share their load order through `VlcPreloadPlatform`.
The loader runs at `AfterAssembliesLoaded`, before vlc-unity's `OnLoad`
first calls the plugin at `BeforeSceneLoad`: a `[DllImport]` whose library
fails to load keeps failing for the rest of the process. It then creates the
process-wide `LibVLC` itself with `VLC_PLUGIN_PATH` pointing at the nightly's
plugins, since vlc-unity's own creation overwrites that variable. On macOS it
relies on the `Assets/Plugins/vlc/Mac/VLCUnityPlugin.dylib` re-export shim:
LibVLCSharp imports the plugin as `VLCUnityPlugin`, which otherwise doesn't
resolve to `libVLCUnityPlugin.dylib` there.

## Running a Linux standalone build on a libVLC 4 nightly (developers)

Without the drop-in folder above, a Linux standalone build finds libVLC only
through `LD_LIBRARY_PATH`. YARG points `VLC_PLUGIN_PATH` at the `vlc/plugins`
folder beside the `libvlc.so.12` that loaded; without one there, vlc-unity's
`OnLoad` points it at `<Product>_Data/Plugins/vlc/plugins`.

VideoLAN's only Linux nightly is a snap. Extract it with `unsquashfs` (no
snapd needed) and keep its `usr/lib` as the nightly's `lib/` folder.

**The nightly must match `LibVLCSharp.dll`'s API era.** libVLC 4's API still
changes between nightlies, and a missing function only fails on its first call.
Run the export check from the top of `vlc/build.sh` against the nightly's
`libvlc.so.12` first. If libvlc renamed a function the DLL imports, the video
falls back to Unity's player and `Player.log` shows
`VLC failed to open the video, falling back to Unity VideoPlayer`, as it does
when libVLC presents no picture within 5s (e.g. no demux or codec modules).

Four things go wrong with a snap on a non-Ubuntu distro:

- **VLC 3's `libvlccore.so.9`.** VLC 3 and 4 both name their core library
  `libvlccore.so.9`. Without the nightly's `lib/` on `LD_LIBRARY_PATH`, VLC 4's
  libvlc binds the distro's VLC 3 core and crashes in `libvlc_media_player_new`.
- **Don't put the snap's `x86_64-linux-gnu/` on `LD_LIBRARY_PATH`.** It holds
  Ubuntu's Mesa, Vulkan loader, X11 and Wayland, which replace the system's and
  break Unity's renderer (`No supported renderers found`). Link only the
  libraries the system lacks into a separate folder (libidn, FFmpeg 60,
  libmatroska, ...), never the graphics stack.
- **No libvlc copies in `<Product>_Data/Plugins/`.** Unity `dlopen`s every
  `.so*` there at startup, so a stale `libvlc.so.12` there claims the SONAME
  before `LD_LIBRARY_PATH`'s nightly can.
- **`libbz2.so.1.0`.** The snap's FFmpeg needs Ubuntu's name for libbz2.
  Fedora names it `libbz2.so.1` (same libbz2 1.0.8 ABI), so link that under
  Ubuntu's name. Without it, `libavformat` fails and the avcodec plugin is
  silently unavailable.

To launch a build against a nightly, with `NIGHTLY` set to the snap's `usr/lib`
and `build/test.x86_64` as the player:

```sh
NIGHTLY=~/vlc_libs/vlc_2026_12_07/lib
DATA=build/test_Data

ls "$DATA"/Plugins/libvlc* 2>/dev/null  # must print nothing

# A gap folder: the bundled libraries the system lacks, never the graphics stack.
GAP=~/.cache/yarg-vlc-gap
rm -rf "$GAP"; mkdir -p "$GAP"
for lib in "$NIGHTLY"/x86_64-linux-gnu/*.so.*; do
    name=$(basename "$lib")
    case $name in libGL*|libEGL*|libgbm*|libvulkan*|libdrm*|libX*|libxcb*|libwayland*) continue ;; esac
    # Matched by architecture: Fedora's /usr/lib holds 32-bit libraries.
    /sbin/ldconfig -p | grep -qF "$name (libc6,x86-64" && continue
    ln -s "$lib" "$GAP/$name"
done
[ -e "$GAP/libbz2.so.1.0" ] || ln -s /usr/lib64/libbz2.so.1 "$GAP/libbz2.so.1.0"

export LD_LIBRARY_PATH="$NIGHTLY:$NIGHTLY/vlc:$GAP"
ldd "$NIGHTLY/libvlccore.so.9" "$NIGHTLY/libvlc.so.12" | grep "not found"  # must print nothing
build/test.x86_64
```

Use your distro's `libbz2.so.1` path in the alias (`/usr/lib64` on Fedora).
Extra arguments go to the player (e.g. `-force-glcore`).

Setting `LD_LIBRARY_PATH` to the nightly alone isn't enough. `libvlccore`
needs `libidn.so.12` from the gap folder, and without it `libVLCUnityPlugin.so`
fails to load (`Player.log`: `Couldn't open ... libVLCUnityPlugin.so, error:
libidn.so.12`), so YARG falls back to Unity's player.
