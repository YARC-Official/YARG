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
dotnet restore --packages "$consumer/packages" --source "$output" --source https://api.nuget.org/v3/index.json
# Confirm the consumer installed this build even if the version exists online.
cmp "$output/YARG.Core.$version.nupkg" "$consumer"/packages/yarg.core/*/*.nupkg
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
