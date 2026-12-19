#!/usr/bin/env bash
set -euo pipefail

# Release builds receive the published tag. Nightlies also pass their bNNNN tag
# and sort between the latest stable version and the next patch.
tag=${1:?Expected a YARG release tag}
if [[ ! "$tag" =~ ^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$ ]]; then
    echo "Expected a stable YARG tag like v0.15.0, got $tag" >&2
    exit 1
fi

if [[ $# == 1 ]]; then
    echo "${tag#v}"
    exit 0
fi

next="${BASH_REMATCH[1]}.${BASH_REMATCH[2]}.$((BASH_REMATCH[3] + 1))"
if [[ $# != 2 || ! "$2" =~ ^b[1-9][0-9]*$ ]]; then
    echo "Expected a nightly build tag like b4491" >&2
    exit 1
fi
echo "$next-nightly.${2#b}"
