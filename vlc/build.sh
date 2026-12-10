#!/usr/bin/env bash
# Shallow-checkout, build and import the VLC video backend assets:
#
#   - LibVLCSharp.dll            (managed binding, dotnet)
#   - libVLCUnityPlugin.so       (Linux native renderer plugin, meson/ninja)
#   - libVLCUnityPlugin.dylib    (macOS universal arm64+x86_64 plugin, meson/ninja)
#   - VLCUnityPlugin.dll         (Windows x86_64 plugin, meson + mingw-w64)
#   - Assets/VLCUnity/Internal   (C# sources shipped with vlc-unity)
#
# Native plugins:
#   Linux  — host build, links against the pinned VLC 4 nightly snap's libvlc
#            (VideoLAN ships no Linux SDK, and the snap has no headers, so
#            they come from the same-commit win64 SDK)
#   Darwin — downloads VLC 4 macOS SDK nightlies, builds a universal dylib
#   Windows x86_64 is always cross-built with mingw-w64 when the toolchain
#   is available (from Linux or macOS). Never pass -Dwatermark=true; that is
#   the Videolabs trial build (60s limit + overlay).
#
# LibVLCSharp, vlc-unity and the libVLC SDK nightlies are pinned below; the
# commits used are persisted in vlc/BUILT_WITH and the result is committed
# with a changelog against the previously built commits.
#
# Usage: ./vlc/build.sh [--no-commit]

set -euo pipefail

NO_COMMIT=false
[[ "${1:-}" == "--no-commit" ]] && NO_COMMIT=true

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
VLC_DIR="$ROOT/vlc"
HOST_OS="$(uname -s)"
HOST_ARCH="$(uname -m)"

LIBVLCSHARP_URL="https://code.videolan.org/videolan/LibVLCSharp.git"
LIBVLCSHARP_DIR="$VLC_DIR/LibVLCSharp"
VLC_UNITY_URL="https://code.videolan.org/videolan/vlc-unity.git"
VLC_UNITY_DIR="$VLC_DIR/vlc-unity"

PROVENANCE="$VLC_DIR/BUILT_WITH"
CHANGELOG_DEPTH=500

# Pinned upstream versions. libVLC 4 is unreleased and its API changes between
# nightlies, so LibVLCSharp, vlc-unity and the libVLC nightlies (VLC_SDK_COMMIT
# below) must come from the same era and move together: a libvlc that lacks a function LibVLCSharp.dll
# imports only fails when that function is first called. Check a new libvlc with
#   strings Assets/Plugins/vlc/LibVLCSharp.dll | grep -E '^libvlc_[a-z0-9_]+$' | sort -u > wanted
#   nm -D --defined-only <libvlc> | awk '{print $3}' | sort -u > have
#   comm -23 wanted have   # only libvlc_unity_* and enum names may remain
# LibVLCSharp must be on master (flat `LibVLCSharp.*` namespace, which the
# Assets/VLCUnity/ sources are written against); 3.x restructured it into
# `LibVLCSharp.Shared.*`, which does not compile against vlc-unity.
LIBVLCSHARP_COMMIT="71e10c001d53b147ac12ab5af954e22e3c6b3e80"
VLC_UNITY_COMMIT="5f3bb75e51ab79f4020c6d5ef0c9749ce4f2bb3b"

# Never enable the Videolabs trial watermark / 60s limiter.
MESON_OPTS=(-Dfatal_warnings=false -Dwatermark=false)

# VLC 4.x nightlies: every platform's artifact must come from the same
# upstream commit, VLC_SDK_COMMIT. VideoLAN builds each platform daily, but
# the folder timestamps differ per platform, so each URL is spelled out
# (pick one date's folder from each of nightly-snap, nightly-macos-arm64,
# nightly-macos-x86_64 and nightly-win64 under artifacts.videolan.org/vlc/).
# Downloaded as needed; not committed (see .gitignore vlc/sdk/).
VLC_SDK_COMMIT="277d9be7"
LINUX_SNAP_URL="https://artifacts.videolan.org/vlc/nightly-snap/20261207-0436/vlc_4.0.0-dev-40209-g277d9be723_amd64.snap"
MACOS_SDK_ARM64_URL="https://artifacts.videolan.org/vlc/nightly-macos-arm64/20261207-0413/vlc-macos-sdk-4.0.0-dev-arm64-277d9be7.tar.gz"
MACOS_SDK_X64_URL="https://artifacts.videolan.org/vlc/nightly-macos-x86_64/20261207-0411/vlc-macos-sdk-4.0.0-dev-intel64-277d9be7.tar.gz"
WIN64_SDK_7Z_URL="https://artifacts.videolan.org/vlc/nightly-win64/20261207-0426/vlc-4.0.0-dev-win64-277d9be7.7z"

die() { echo "error: $*" >&2; exit 1; }
log() { echo "==> $*"; }

# Prints a tool that reads the win64 nightly's .7z: 7-Zip, or a libarchive tar
# (macOS's tar, or bsdtar on Linux).
SEVEN_ZIP_NEEDED="7z, 7zz or bsdtar is needed to extract the win64 SDK"
seven_zip_tool() {
    local t
    for t in 7zz 7z; do
        command -v "$t" && return 0
    done
    for t in bsdtar tar; do
        if command -v "$t" >/dev/null && "$t" --version 2>/dev/null | grep -q bsdtar; then
            command -v "$t"
            return 0
        fi
    done
    return 1
}

# A partial bump would build plugins against different libVLC commits.
for url in "$LINUX_SNAP_URL" "$MACOS_SDK_ARM64_URL" "$MACOS_SDK_X64_URL" \
        "$WIN64_SDK_7Z_URL"; do
    [[ "$url" == *"$VLC_SDK_COMMIT"* ]] || die "nightly URL is not from VLC_SDK_COMMIT $VLC_SDK_COMMIT: $url"
done

# Homebrew tools (meson, ninja, pkg-config, mingw) live here on macOS.
if [[ "$HOST_OS" == Darwin ]]; then
    [[ -d /opt/homebrew/bin ]] && export PATH="/opt/homebrew/bin:$PATH"
    [[ -d /usr/local/bin ]] && export PATH="/usr/local/bin:$PATH"
fi

prev_libvlcsharp="$(sed -n 's/^libvlcsharp=//p' "$PROVENANCE" 2>/dev/null || true)"
prev_vlc_unity="$(sed -n 's/^vlc-unity=//p' "$PROVENANCE" 2>/dev/null || true)"
prev_macos_sdk="$(sed -n 's/^libvlc-macos-sdk=//p' "$PROVENANCE" 2>/dev/null || true)"
prev_win64_sdk="$(sed -n 's/^libvlc-win64-sdk=//p' "$PROVENANCE" 2>/dev/null || true)"
prev_linux_snap="$(sed -n 's/^libvlc-linux-snap=//p' "$PROVENANCE" 2>/dev/null || true)"

have_mingw=false
command -v x86_64-w64-mingw32-g++ >/dev/null && have_mingw=true

# ---------------------------------------------------------------------------
# Prerequisites
# ---------------------------------------------------------------------------
for tool in git dotnet meson ninja pkg-config curl; do
    command -v "$tool" >/dev/null || die "$tool not found in PATH"
done

case "$HOST_OS" in
    Linux)
        for tool in strip readelf; do
            command -v "$tool" >/dev/null || die "$tool not found in PATH"
        done
        # The nightly snap is a squashfs image; libvlc's headers come from the win64 SDK archive.
        command -v unsquashfs >/dev/null || die "unsquashfs not found in PATH (install squashfs-tools)"
        seven_zip_tool >/dev/null || die "$SEVEN_ZIP_NEEDED"
        ;;
    Darwin)
        for tool in clang lipo install_name_tool strip; do
            command -v "$tool" >/dev/null || die "$tool not found in PATH"
        done
        ;;
    *)
        die "native plugin build is only supported on Linux and macOS (host: $HOST_OS)"
        ;;
esac

# ---------------------------------------------------------------------------
# Shallow checkouts
# ---------------------------------------------------------------------------
clone_shallow() {
    local url="$1" dir="$2" commit="$3"
    log "Cloning $url @ ${commit:0:9} (depth 1)"
    rm -rf "$dir"
    git init --quiet "$dir"
    git -C "$dir" remote add origin "$url"
    git -C "$dir" fetch --quiet --depth 1 origin "$commit"
    git -C "$dir" checkout --quiet --detach FETCH_HEAD
}

# Widen the shallow history just enough to diff against the previously built
# commit; silently gives up if it is older than what we fetched.
changes_since() {
    local dir="$1" prev="$2"
    [[ -n "$prev" ]] || return 0
    (
        cd "$dir" &&
        git fetch --quiet --deepen="$CHANGELOG_DEPTH" origin &&
        git merge-base --is-ancestor "$prev" HEAD &&
        git log --oneline --no-decorate "$prev"..HEAD
    ) 2>/dev/null || echo "(changes since $prev not available: outside fetched history)"
}

clone_shallow "$LIBVLCSHARP_URL" "$LIBVLCSHARP_DIR" "$LIBVLCSHARP_COMMIT"
clone_shallow "$VLC_UNITY_URL" "$VLC_UNITY_DIR" "$VLC_UNITY_COMMIT"

libvlcsharp_hash="$(git -C "$LIBVLCSHARP_DIR" rev-parse HEAD)"
vlc_unity_hash="$(git -C "$VLC_UNITY_DIR" rev-parse HEAD)"
log "LibVLCSharp @ ${libvlcsharp_hash:0:9}, vlc-unity @ ${vlc_unity_hash:0:9}"

libvlcsharp_changes="$(changes_since "$LIBVLCSHARP_DIR" "$prev_libvlcsharp")"
vlc_unity_changes="$(changes_since "$VLC_UNITY_DIR" "$prev_vlc_unity")"

# ---------------------------------------------------------------------------
# LibVLCSharp.dll
# ---------------------------------------------------------------------------
log "Building LibVLCSharp.dll"
OUT="$VLC_DIR/out"
rm -rf "$OUT"
# TargetFrameworks= overrides the multi-targeted csproj. Otherwise dotnet
# evaluates net9.0-android (and friends) and demands the Android workload.
dotnet build "$LIBVLCSHARP_DIR/src/LibVLCSharp/LibVLCSharp.csproj" -c Release \
    -p:DefineConstants="UNITY DESKTOP" -f netstandard2.1 \
    -p:TargetFrameworks=netstandard2.1 -o "$OUT" --nologo -v q

# ---------------------------------------------------------------------------
# Native plugins
# ---------------------------------------------------------------------------
macos_sdk_hash=""
win64_sdk_hash=""
linux_snap_hash=""
built_windows=false

set_pc_prefix() {
    local pc="$1" abs="$2" tmp
    tmp="$(mktemp)"
    sed "s|^prefix=.*|prefix=$abs|" "$pc" > "$tmp"
    mv "$tmp" "$pc"
}

# An extracted SDK records the libVLC commit it came from; it is reused only while that
# matches VLC_SDK_COMMIT and the given files exist.
# Usage: sdk_is_current <dir> <file that must exist>...
sdk_is_current() {
    local dir="$1" f
    shift
    [[ "$(cat "$dir/.sdk-commit" 2>/dev/null)" == "$VLC_SDK_COMMIT" ]] || return 1
    for f in "$@"; do
        [[ -e "$f" ]] || return 1
    done
}

mark_sdk_current() {
    echo "$VLC_SDK_COMMIT" > "$1/.sdk-commit"
}

# Size the server reports for url, or empty when it can't be reached (offline).
remote_size() {
    curl -sIL --max-time 20 "$1" 2>/dev/null \
        | tr -d '\r' | awk 'tolower($1) == "content-length:" { size = $2 } END { print size }'
}

# A local copy is usable when it's complete: its size matches the server's.
# Offline, any existing copy is trusted.
complete_copy() {
    local file="$1" expected="$2"
    [[ -f "$file" ]] || return 1
    [[ -z "$expected" ]] && return 0
    [[ "$(wc -c < "$file" | tr -d ' ')" == "$expected" ]]
}

# Fetch url to dest, reusing a complete copy already at dest or in the user's
# downloads folder (matched by the URL's file name, as a browser saves it).
download() {
    local url="$1" dest="$2"
    local name expected dir
    name="$(basename "$url")"
    expected="$(remote_size "$url")"
    mkdir -p "$(dirname "$dest")"

    if complete_copy "$dest" "$expected"; then
        return
    fi
    rm -f "$dest"

    local dirs=()
    command -v xdg-user-dir >/dev/null && dirs+=("$(xdg-user-dir DOWNLOAD 2>/dev/null || true)")
    dirs+=("$HOME/Downloads")
    for dir in "${dirs[@]}"; do
        [[ -n "$dir" && "$dir" != "$HOME" ]] || continue
        if complete_copy "$dir/$name" "$expected"; then
            log "Using already-downloaded $dir/$name"
            # A hard link costs no space; across filesystems, copy.
            ln -f "$dir/$name" "$dest" 2>/dev/null || cp "$dir/$name" "$dest"
            return
        fi
    done

    log "Downloading $name"
    # Into a .part file, so an interrupted download is never mistaken for a complete one.
    curl -L --fail --retry 3 -o "$dest.part" "$url"
    mv "$dest.part" "$dest"
}

write_darwin_cross_file() {
    local arch="$1" cpu_family="$2" dest="$3"
    cat > "$dest" <<EOF
[binaries]
c = ['clang', '-arch', '$arch']
cpp = ['clang++', '-arch', '$arch']
objc = ['clang', '-arch', '$arch']
objcpp = ['clang++', '-arch', '$arch']
ar = 'ar'
strip = 'strip'
pkg-config = 'pkg-config'

[host_machine]
system = 'darwin'
cpu_family = '$cpu_family'
cpu = '$arch'
endian = 'little'
EOF
}

fetch_macos_sdk() {
    local url="$1" dest="$2" tarball="$3"
    if ! sdk_is_current "$dest" "$dest/lib/pkgconfig/libvlc.pc"; then
        download "$url" "$tarball"
        log "Extracting $(basename "$tarball")"
        rm -rf "$dest"
        mkdir -p "$dest"
        tar -xzf "$tarball" -C "$dest"
        mark_sdk_current "$dest"
    fi
    set_pc_prefix "$dest/lib/pkgconfig/libvlc.pc" "$(cd "$dest" && pwd)"
}

# Replace every LC_RPATH with @loader_path so dyld looks next to the plugin.
set_loader_rpath() {
    local dylib="$1" rpath
    while rpath="$(otool -l "$dylib" | awk '/cmd LC_RPATH$/{c=1} c && /path /{print $2; exit}')" \
            && [[ -n "$rpath" ]]; do
        install_name_tool -delete_rpath "$rpath" "$dylib"
    done
    install_name_tool -add_rpath "@loader_path" "$dylib"
}

build_macos_arch() {
    local arch="$1" cpu_family="$2" sdk="$3"
    local builddir="$VLC_UNITY_DIR/build_macos_$arch"
    local meson_args=(setup "$builddir" --buildtype release "${MESON_OPTS[@]}")

    if [[ "$HOST_ARCH" != "$arch" ]]; then
        local cross="$VLC_DIR/sdk/macos-$arch.cross.ini"
        write_darwin_cross_file "$arch" "$cpu_family" "$cross"
        meson_args+=(--cross-file "$cross")
        log "Building libVLCUnityPlugin.dylib ($arch, cross)"
    else
        log "Building libVLCUnityPlugin.dylib ($arch, native)"
    fi

    rm -rf "$builddir"
    (
        cd "$VLC_UNITY_DIR"
        PKG_CONFIG_LIBDIR="$sdk/lib/pkgconfig" PKG_CONFIG_PATH="" \
            meson "${meson_args[@]}"
        ninja -C "$builddir"
    )
    local dylib="$builddir/PluginSource/libVLCUnityPlugin.dylib"
    [[ -f "$dylib" ]] || die "meson did not produce $dylib"
    set_loader_rpath "$dylib"
    strip -x "$dylib"
}

# VideoLAN's only Linux nightly is a snap: libvlc/libvlccore and a libvlc.pc
# with a CI prefix, but an empty include/. Link against its libraries, with
# headers from the same-commit win64 SDK (libvlc's headers don't vary by
# platform), through a libvlc.pc of our own.
fetch_linux_snap() {
    local dest="$1"
    local libdir="$dest/snap/usr/lib"
    local win64="$VLC_DIR/sdk/win64"

    # Cheap when already extracted; also re-points the win64 libvlc.pc at this checkout.
    fetch_win64_sdk "$win64"
    [[ -f "$win64/include/vlc/vlc.h" ]] || die "win64 SDK has no include/vlc/vlc.h"

    if ! sdk_is_current "$dest" "$libdir/libvlc.so" "$libdir/pkgconfig/libvlc.pc"; then
        local snap="$VLC_DIR/sdk/$(basename "$LINUX_SNAP_URL")"
        download "$LINUX_SNAP_URL" "$snap"
        log "Extracting libvlc from $(basename "$snap")"
        rm -rf "$dest"
        mkdir -p "$dest"
        unsquashfs -q -f -d "$dest/snap" "$snap" \
            'usr/lib/libvlc.so*' 'usr/lib/libvlccore.so*' usr/lib/pkgconfig/libvlc.pc >/dev/null
        [[ -e "$libdir/libvlc.so" ]] || die "$(basename "$snap") has no usr/lib/libvlc.so"
        mark_sdk_current "$dest"
    fi

    local version
    version="$(sed -n 's/^Version: *//p' "$libdir/pkgconfig/libvlc.pc")"
    [[ -n "$version" ]] || die "$(basename "$LINUX_SNAP_URL") has no libvlc.pc version"

    # Paths relative to this file (${pcfiledir}), so one vlc/sdk works wherever the checkout
    # is mounted (host or container). Rewritten on every run.
    local pc="$dest/lib/pkgconfig/libvlc.pc"
    mkdir -p "$(dirname "$pc")"
    cat > "$pc" <<EOF
libdir=\${pcfiledir}/../../snap/usr/lib
includedir=\${pcfiledir}/../../../win64/include

Name: LibVLC control API
Description: VLC media player external control library (nightly snap $VLC_SDK_COMMIT)
Version: $version
Cflags: -I\${includedir}
Libs: -L\${libdir} -lvlc
EOF
}

build_plugin_linux() {
    local sdk="$VLC_DIR/sdk/linux-x86_64"
    fetch_linux_snap "$sdk"

    log "Building libVLCUnityPlugin.so"
    cd "$VLC_UNITY_DIR"
    rm -rf build_linux_x86_64
    # PKG_CONFIG_PATH, not PKG_CONFIG_LIBDIR: gl, egl, x11, gbm and libdrm still come from the system.
    PKG_CONFIG_PATH="$sdk/lib/pkgconfig${PKG_CONFIG_PATH:+:$PKG_CONFIG_PATH}" \
        meson setup build_linux_x86_64 --buildtype release "${MESON_OPTS[@]}"
    ninja -C build_linux_x86_64

    # The build-dir library's RUNPATH also holds the snap's libdir from pkg-config, an absolute
    # path on this machine (or in the container). Installing rewrites it to vlc-unity's
    # install_rpath ($ORIGIN), so ship the staged copy.
    rm -rf build_linux_x86_64/stage
    meson install -C build_linux_x86_64 --no-rebuild --quiet --destdir "$PWD/build_linux_x86_64/stage"
    local staged
    staged="$(find build_linux_x86_64/stage -name libVLCUnityPlugin.so -type f | head -n1)"
    [[ -n "$staged" ]] || die "meson install did not stage libVLCUnityPlugin.so"
    cp "$staged" "$VLC_UNITY_DIR/libVLCUnityPlugin.so"
    strip --strip-unneeded "$VLC_UNITY_DIR/libVLCUnityPlugin.so"

    local runpath
    runpath="$(readelf -d "$VLC_UNITY_DIR/libVLCUnityPlugin.so" | sed -n 's/.*(RUNPATH).*\[\(.*\)\]/\1/p')"
    [[ "$runpath" == '$ORIGIN' ]] || die "libVLCUnityPlugin.so RUNPATH is '$runpath', expected \$ORIGIN"
    linux_snap_hash="$VLC_SDK_COMMIT"
}

build_plugin_macos() {
    local sdk_root="$VLC_DIR/sdk"
    local sdk_arm="$sdk_root/macos-arm64"
    local sdk_x64="$sdk_root/macos-x86_64"

    fetch_macos_sdk "$MACOS_SDK_ARM64_URL" "$sdk_arm" \
        "$sdk_root/vlc-macos-sdk-arm64-${VLC_SDK_COMMIT}.tar.gz"
    fetch_macos_sdk "$MACOS_SDK_X64_URL" "$sdk_x64" \
        "$sdk_root/vlc-macos-sdk-x86_64-${VLC_SDK_COMMIT}.tar.gz"

    build_macos_arch arm64 aarch64 "$sdk_arm"
    build_macos_arch x86_64 x86_64 "$sdk_x64"

    log "Creating universal libVLCUnityPlugin.dylib"
    lipo -create \
        "$VLC_UNITY_DIR/build_macos_arm64/PluginSource/libVLCUnityPlugin.dylib" \
        "$VLC_UNITY_DIR/build_macos_x86_64/PluginSource/libVLCUnityPlugin.dylib" \
        -output "$VLC_UNITY_DIR/libVLCUnityPlugin.dylib"
    lipo -info "$VLC_UNITY_DIR/libVLCUnityPlugin.dylib"
    macos_sdk_hash="$VLC_SDK_COMMIT"
}

# GNU ld does not understand LLVM's -Wl,-pdb= (vlc-unity's Windows link line).
drop_llvm_pdb_flag() {
    python3 - <<'PY'
from pathlib import Path
p = Path("PluginSource/meson.build")
t = p.read_text()
old = """    vlc_unity_ldflags += [ '-static-libgcc', '-static-libstdc++', '-shared',
                           '-Wl,-pdb=' ]"""
new = """    vlc_unity_ldflags += [ '-static-libgcc', '-static-libstdc++', '-shared' ]"""
if old not in t:
    raise SystemExit("vlc-unity PluginSource/meson.build: expected -Wl,-pdb= link args not found")
p.write_text(t.replace(old, new, 1))
PY
}

fetch_win64_sdk() {
    local dest="$1"
    if ! sdk_is_current "$dest" "$dest/lib/pkgconfig/libvlc.pc"; then
        # Only the .7z carries sdk/; the nightly's .zip has none.
        local archive="$VLC_DIR/sdk/vlc-4.0.0-dev-win64-${VLC_SDK_COMMIT}.7z"
        local tool tmp sdk_src
        tool="$(seven_zip_tool)" || die "$SEVEN_ZIP_NEEDED"
        download "$WIN64_SDK_7Z_URL" "$archive"
        log "Extracting $(basename "$archive")"
        rm -rf "$dest"
        mkdir -p "$dest"
        tmp="$(mktemp -d)"
        case "$(basename "$tool")" in
            7z|7zz) "$tool" x -y -o"$tmp" "$archive" "vlc-4.0.0-dev/sdk/*" >/dev/null ;;
            *)      "$tool" -xf "$archive" -C "$tmp" vlc-4.0.0-dev/sdk ;;
        esac
        # Nightly layout: vlc-4.0.0-dev/sdk/{include,lib}
        sdk_src="$(find "$tmp" -type d -name sdk | head -n1)"
        [[ -n "$sdk_src" ]] || die "win64 archive did not contain an sdk/ directory"
        mv "$sdk_src"/* "$dest/"
        rm -rf "$tmp"
        mark_sdk_current "$dest"
    fi
    set_pc_prefix "$dest/lib/pkgconfig/libvlc.pc" "$(cd "$dest" && pwd)"
}

build_plugin_windows() {
    local sdk="$VLC_DIR/sdk/win64"
    fetch_win64_sdk "$sdk"

    log "Building VLCUnityPlugin.dll (x86_64 mingw, non-trial)"
    (
        cd "$VLC_UNITY_DIR"
        drop_llvm_pdb_flag
        local cross="$VLC_DIR/sdk/windows-x86_64.cross.ini"
        cat > "$cross" <<'EOF'
[binaries]
c = 'x86_64-w64-mingw32-gcc'
cpp = 'x86_64-w64-mingw32-g++'
ar = 'x86_64-w64-mingw32-ar'
strip = 'x86_64-w64-mingw32-strip'
pkg-config = 'pkg-config'
windres = 'x86_64-w64-mingw32-windres'

[built-in options]
c_link_args = ['-static-libgcc', '-Wl,-Bstatic', '-lwinpthread', '-Wl,-Bdynamic']
cpp_link_args = ['-static-libgcc', '-static-libstdc++', '-Wl,-Bstatic', '-lwinpthread', '-Wl,-Bdynamic']

[host_machine]
system = 'windows'
cpu_family = 'x86_64'
cpu = 'x86_64'
endian = 'little'
EOF
        rm -rf build_windows
        PKG_CONFIG_LIBDIR="$sdk/lib/pkgconfig" PKG_CONFIG_PATH="" \
            meson setup build_windows --buildtype release "${MESON_OPTS[@]}" \
            --cross-file "$cross"
        ninja -C build_windows
    )
    local dll="$VLC_UNITY_DIR/build_windows/PluginSource/libVLCUnityPlugin.dll"
    [[ -f "$dll" ]] || die "meson did not produce $dll"
    x86_64-w64-mingw32-strip --strip-unneeded "$dll"
    # Unity DllImport("VLCUnityPlugin") — drop the MinGW lib prefix.
    cp "$dll" "$VLC_UNITY_DIR/VLCUnityPlugin.dll"
    win64_sdk_hash="$VLC_SDK_COMMIT"
    built_windows=true
}

case "$HOST_OS" in
    Linux)  build_plugin_linux ;;
    Darwin) build_plugin_macos ;;
esac

if $have_mingw; then
    build_plugin_windows
else
    log "mingw-w64 not found; skipping Windows plugin (install x86_64-w64-mingw32-g++)"
fi

# ---------------------------------------------------------------------------
# Import assets into the Unity project
# ---------------------------------------------------------------------------
log "Copying assets"
install -m 644 "$OUT/LibVLCSharp.dll" "$ROOT/Assets/Plugins/vlc/LibVLCSharp.dll"

case "$HOST_OS" in
    Linux)
        install -d "$ROOT/Assets/Plugins/vlc/Linux/x86_64"
        install -m 644 "$VLC_UNITY_DIR/libVLCUnityPlugin.so" \
            "$ROOT/Assets/Plugins/vlc/Linux/x86_64/libVLCUnityPlugin.so"
        ;;
    Darwin)
        install -d "$ROOT/Assets/Plugins/vlc/Mac"
        install -m 755 "$VLC_UNITY_DIR/libVLCUnityPlugin.dylib" \
            "$ROOT/Assets/Plugins/vlc/Mac/libVLCUnityPlugin.dylib"
        ;;
esac

if $built_windows; then
    install -d "$ROOT/Assets/Plugins/vlc/Windows/x86_64"
    install -m 644 "$VLC_UNITY_DIR/VLCUnityPlugin.dll" \
        "$ROOT/Assets/Plugins/vlc/Windows/x86_64/VLCUnityPlugin.dll"
fi

# Mirror the C# sources we ship (Internal/ + asmdef); deletes files the
# upstream removed. Metas come from upstream so GUIDs stay stable.
rm -rf "$ROOT/Assets/VLCUnity/Internal"
cp -r "$VLC_UNITY_DIR/Assets/VLCUnity/Internal" "$ROOT/Assets/VLCUnity/Internal"
cp "$VLC_UNITY_DIR/Assets/VLCUnity/VLCUnity.asmdef" "$ROOT/Assets/VLCUnity/"
cp "$VLC_UNITY_DIR/Assets/VLCUnity/VLCUnity.asmdef.meta" "$ROOT/Assets/VLCUnity/"
cp "$VLC_UNITY_DIR/Assets/VLCUnity/Internal.meta" "$ROOT/Assets/VLCUnity/"

# Re-apply YARG's patches onto the imported sources. Patches are against the
# imported tree (Assets/VLCUnity/...), not the gitignored checkout.
if compgen -G "$VLC_DIR/patches/*.patch" > /dev/null; then
    log "Applying vlc/patches"
    for patch in "$VLC_DIR"/patches/*.patch; do
        git -C "$ROOT" apply --whitespace=nowarn "$patch"
    done
fi

rm -rf "$OUT"

# ---------------------------------------------------------------------------
# Provenance + commit
# ---------------------------------------------------------------------------
{
    echo "# Provenance of the VLC assets committed to the repo (LibVLCSharp.dll,"
    echo "# libVLCUnityPlugin.{so,dylib} / VLCUnityPlugin.dll and the"
    echo "# Assets/VLCUnity/ C# sources)."
    echo "# Managed by vlc/build.sh; committed together with the assets so we always"
    echo "# know which upstream commits the binaries were built from."
    echo "libvlcsharp=$libvlcsharp_hash"
    echo "vlc-unity=$vlc_unity_hash"
    echo "date=$(date +%F)"
    if [[ -n "$macos_sdk_hash" ]]; then
        echo "libvlc-macos-sdk=$macos_sdk_hash"
    elif [[ -n "$prev_macos_sdk" ]]; then
        echo "libvlc-macos-sdk=$prev_macos_sdk"
    fi
    if [[ -n "$win64_sdk_hash" ]]; then
        echo "libvlc-win64-sdk=$win64_sdk_hash"
    elif [[ -n "$prev_win64_sdk" ]]; then
        echo "libvlc-win64-sdk=$prev_win64_sdk"
    fi
    if [[ -n "$linux_snap_hash" ]]; then
        echo "libvlc-linux-snap=$linux_snap_hash"
    elif [[ -n "$prev_linux_snap" ]]; then
        echo "libvlc-linux-snap=$prev_linux_snap"
    fi
} > "$PROVENANCE"

cd "$ROOT"
git add Assets/VLCUnity Assets/Plugins/vlc vlc/BUILT_WITH vlc/build.sh vlc/BUILDING.md vlc/patches

if $NO_COMMIT; then
    log "--no-commit: changes staged, not committed"
    exit 0
fi

if git diff --cached --quiet; then
    log "Nothing changed, skipping commit"
    exit 0
fi

MSG="$(mktemp)"
trap 'rm -f "$MSG"' EXIT
{
    echo "Updating vlc assets"
    echo
    echo "LibVLCSharp: $libvlcsharp_hash"
    echo "vlc-unity: $vlc_unity_hash"
    if [[ -n "$macos_sdk_hash" ]]; then
        echo "libvlc macOS SDK: $macos_sdk_hash"
    fi
    if [[ -n "$win64_sdk_hash" ]]; then
        echo "libvlc win64 SDK: $win64_sdk_hash"
    fi
    if [[ -n "$linux_snap_hash" ]]; then
        echo "libvlc Linux snap: $linux_snap_hash"
    fi
    if [[ -n "$libvlcsharp_changes" ]]; then
        echo
        echo "LibVLCSharp changes since ${prev_libvlcsharp:0:9}:"
        echo "$libvlcsharp_changes"
    fi
    if [[ -n "$vlc_unity_changes" ]]; then
        echo
        echo "vlc-unity changes since ${prev_vlc_unity:0:9}:"
        echo "$vlc_unity_changes"
    fi
} > "$MSG"

git commit --quiet -F "$MSG"
log "Committed new vlc assets"
