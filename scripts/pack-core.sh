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

# Exercise NuGet restore, managed dependencies and native loading outside the checkout.
consumer=$(mktemp -d)
trap 'rm -rf "$consumer"' EXIT
cd "$consumer"
dotnet new console --no-restore --name Consumer --output .
dotnet add package YARG.Core --version "$version" --no-restore
dotnet restore --packages "$consumer/packages" --source "$output" --source https://api.nuget.org/v3/index.json
# Confirm the consumer installed this build even if the version exists online.
cmp "$output/YARG.Core.$version.nupkg" "$consumer"/packages/yarg.core/*/*.nupkg
cat > Program.cs <<'CS'
using YARG.Core.IO;

File.WriteAllBytes("pixel.png", Convert.FromBase64String(
    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
using var image = YARGImage.Load("pixel.png");
if (image is not { Width: 1, Height: 1 })
    throw new Exception("Image decoding failed");
CS
dotnet run --no-restore
