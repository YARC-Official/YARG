#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
version=${1:?Supply a package version, e.g. 0.1.0-preview.1}
if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
    echo "Expected major.minor.patch with an optional prerelease suffix" >&2
    exit 1
fi

output="$PWD/YARG.Core/.artifacts/packages"
dotnet pack YARG.Core/YARG.Core/YARG.Core.csproj -c Release -o "$output" \
    -p:PackageVersion="$version" -p:RepositoryCommit="$(git rev-parse HEAD)" \
    -p:StbNativeRoot="$PWD/Assets/Plugins/STB2CSharp"

bash scripts/tests/core-consumer.sh "$output" "$version"
