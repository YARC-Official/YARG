#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

expect_version() {
    local expected=$1 actual
    shift
    actual=$(bash core-package-version.sh "$@")
    if [[ "$actual" != "$expected" ]]; then
        echo "Expected $expected for $*, got $actual" >&2
        exit 1
    fi
}

expect_invalid() {
    if bash core-package-version.sh "$@" 2>/dev/null; then
        echo "Accepted invalid input: $*" >&2
        exit 1
    fi
}

expect_version 0.15.0 v0.15.0
expect_version 0.15.1-nightly.4491 v0.15.0 b4491
expect_version 1.2.10-nightly.10 v1.2.9 b10
expect_version 1.2.10 v1.2.10
expect_version 1.2.11-nightly.11 v1.2.10 b11
expect_invalid
for tag in 0.15.0 v0.15 v0.15.0-rc.1 v01.0.0 v1.00.1 v1.0.01; do
    expect_invalid "$tag"
done
for build in '' 12 b b0 b01 b-1 b12rc; do
    expect_invalid v0.15.0 "$build"
done
expect_invalid v0.15.0 b12 extra
