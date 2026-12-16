#!/usr/bin/env bash
set -euo pipefail

output=$(cd "$1" && pwd)
version=${2:?Supply the package version}

# Exercise NuGet restore, managed dependencies and native loading outside the checkout.
consumer=$(mktemp -d)
trap 'rm -rf "$consumer"' EXIT
cd "$consumer"
dotnet new console --no-restore --name Consumer --output .
dotnet add package YARG.Core --version "$version" --no-restore
# Keep the feed URL out of Windows shell path conversion. Resolve Core only
# from the package under test, even if the same version exists on NuGet.org.
mkdir feed
cp "$output/YARG.Core.$version.nupkg" feed/
cat > NuGet.Config <<'XML'
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="./feed" />
    <add key="nuget" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="YARG.Core" /></packageSource>
    <packageSource key="nuget"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
XML
dotnet restore --packages ./packages --configfile NuGet.Config
git diff --no-index --quiet -- feed/*.nupkg packages/yarg.core/*/*.nupkg
cat > Program.cs <<'CS'
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.IO;
using YARG.Core.Parsing;

const string text = """
    [Song]
    {
        Resolution = 192
    }
    [SyncTrack]
    {
        0 = TS 4
        0 = B 120000
    }
    [Events]
    {
    }
    [ExpertSingle]
    {
        192 = N 0 0
    }
    """;
var chart = SongChart.FromDotChart(ParseSettings.Default_Chart, text.AsSpan());
var notes = chart.FiveFretGuitar.GetDifficulty(Difficulty.Expert).Notes;
if (chart.Resolution != 192 || notes.Count != 1 || notes[0].Tick != 192)
    throw new Exception("Unexpected chart contents");

File.WriteAllBytes("pixel.png", Convert.FromBase64String(
    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
using var image = YARGImage.Load("pixel.png");
if (image is not { Width: 1, Height: 1 })
    throw new Exception("Image decoding failed");
CS
dotnet run --no-restore
