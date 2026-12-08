#!/usr/bin/env bash
# Launch a Linux standalone build of YARG against a libVLC 4 nightly snap's
# libraries, without installing anything. See vlc/BUILDING.md ("Running a
# Linux standalone build on a libVLC 4 nightly") for why each step is needed.
#
# Usage: ./vlc/run-linux-nightly.sh <nightly lib dir> <player executable> [player args...]
#   <nightly lib dir>    the snap's usr/lib (holds libvlc.so.12, vlc/, x86_64-linux-gnu/)
#   <player executable>  e.g. build/test.x86_64 (its <name>_Data/ must sit beside it)
#
# Example: ./vlc/run-linux-nightly.sh ~/oss_coding/vlc_libs/vlc_2026_12_07/lib build/test.x86_64

set -euo pipefail

die() { echo "error: $*" >&2; exit 1; }

[[ $# -ge 2 ]] || die "usage: $0 <nightly lib dir> <player executable> [player args...]"
NIGHTLY="$(realpath "$1")"
PLAYER="$(realpath "$2")"
shift 2

[[ -e $NIGHTLY/libvlc.so.12 ]] || die "$NIGHTLY has no libvlc.so.12 (expected a libVLC 4 snap's usr/lib)"
[[ -d $NIGHTLY/vlc/plugins ]] || die "$NIGHTLY has no vlc/plugins"
[[ -x $PLAYER ]] || die "$PLAYER is not an executable"
DATA="${PLAYER%.*}_Data"
[[ -d $DATA/Plugins ]] || die "$DATA/Plugins not found next to $PLAYER"

# A libvlc in the player's Plugins folder would be dlopened by Unity at startup
# and claim the libvlc.so.12 SONAME before the nightly's.
stale=$(find "$DATA/Plugins" -maxdepth 1 -name 'libvlc*.so*' | head -1)
[[ -z $stale ]] || die "remove libvlc copies from $DATA/Plugins first (found $stale)"

# vlc-unity's OnLoad points VLC_PLUGIN_PATH at <Data>/Plugins/vlc/plugins.
ln -sfn "$NIGHTLY/vlc" "$DATA/Plugins/vlc"

# The bundle's third-party libraries the system lacks, never its graphics stack:
# Ubuntu's Mesa/Vulkan/X11 would replace the system's and break Unity's renderer.
GAP="${XDG_CACHE_HOME:-$HOME/.cache}/yarg-vlc-gap"
rm -rf "$GAP"
mkdir -p "$GAP"
for lib in "$NIGHTLY"/x86_64-linux-gnu/*.so.*; do
    [[ -e $lib ]] || continue
    name=$(basename "$lib")
    [[ $name =~ \.so\.[0-9]+(\.[0-9]+)?$ ]] || continue
    case $name in libGL*|libEGL*|libgbm*|libvulkan*|libdrm*|libX*|libxcb*|libwayland*) continue ;; esac
    for dir in /usr/lib64 /usr/lib /lib64 /usr/lib/x86_64-linux-gnu /usr/local/lib; do
        [[ -e $dir/$name ]] && continue 2
    done
    ln -s "$lib" "$GAP/$name"
done

# The snap's FFmpeg links Ubuntu's libbz2.so.1.0; Fedora names the same ABI libbz2.so.1.
if [[ ! -e $GAP/libbz2.so.1.0 ]]; then
    for dir in /usr/lib64 /usr/lib/x86_64-linux-gnu /usr/lib; do
        if [[ -e $dir/libbz2.so.1 ]]; then
            ln -s "$dir/libbz2.so.1" "$GAP/libbz2.so.1.0"
            break
        fi
    done
fi

export LD_LIBRARY_PATH="$NIGHTLY:$NIGHTLY/vlc:$GAP${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"

# Fail here, not silently in-game, if libVLC's core still can't load.
missing=$(ldd "$NIGHTLY/libvlccore.so.9" "$NIGHTLY/libvlc.so.12" | grep "not found" || true)
[[ -z $missing ]] || die "libVLC dependencies still missing:"$'\n'"$missing"

echo "==> $(ls "$GAP" | wc -l) bundled libraries linked into $GAP"
echo "==> LD_LIBRARY_PATH=$LD_LIBRARY_PATH"
exec "$PLAYER" "$@"
