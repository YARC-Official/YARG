using System;
using System.IO;
using System.Text.RegularExpressions;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Core.IO;
using YARG.Core.Song;
using YARG.Core.Utility;

namespace YARG.Core.Replays
{
    public class ReplayInfo
    {
        public readonly string FilePath;
        public readonly string ReplayName;

        public readonly int ReplayVersion;
        public readonly int EngineVersion;
        public readonly HashWrapper ReplayChecksum;

        public readonly string SongName;
        public readonly string ArtistName;
        public readonly string CharterName;
        public readonly float SongSpeed;
        public readonly int BandScore;
        public readonly StarAmount BandStars;
        public readonly double ReplayLength;
        public readonly DateTime Date;
        public readonly HashWrapper SongChecksum;

        public readonly PauseInfo[] Pauses;
        public readonly bool CensorshipEnabled;

        public readonly ReplayStats[] Stats;

        public ReplayInfo(string path, string replayName, int replayVersion, int engineVerion, in HashWrapper replayChecksum, string song, string artist, string charter, in HashWrapper songChecksum, in DateTime date, float speed, double length, int score, StarAmount stars, PauseInfo[] pauses, bool censorshipEnabled, ReplayStats[] stats)
        {
            FilePath = path;
            ReplayName = replayName;

            ReplayVersion = replayVersion;
            EngineVersion = engineVerion;
            ReplayChecksum = replayChecksum;

            SongName = song;
            ArtistName = artist;
            CharterName = charter;
            SongChecksum = songChecksum;
            Date = date;
            SongSpeed = speed;
            ReplayLength = length;
            BandScore = score;
            BandStars = stars;

            Pauses = pauses;
            CensorshipEnabled = censorshipEnabled;

            Stats = stats;
        }

        public ReplayInfo(string path, FixedArrayStream stream)
            : this(path, ref stream) {}

        /// <summary>
        /// Reads metadata serialized in the current cache's layout while retaining the replay file's version.
        /// </summary>
        public ReplayInfo(string path, ref FixedArrayStream stream, int sourceReplayVersion)
            : this(path, ref stream)
        {
            ReplayVersion = sourceReplayVersion;
        }

        public ReplayInfo(string path, ref FixedArrayStream stream)
        {
            FilePath = path;

            ReplayVersion = stream.Read<int>(Endianness.Little);
            EngineVersion = stream.Read<int>(Endianness.Little);
            ReplayChecksum = HashWrapper.Deserialize(ref stream);

            SongName = stream.ReadString();
            ArtistName = stream.ReadString();
            CharterName = stream.ReadString();
            SongChecksum = HashWrapper.Deserialize(ref stream);
            Date = DateTime.FromBinary(stream.Read<long>(Endianness.Little));
            SongSpeed = stream.Read<float>(Endianness.Little);
            ReplayLength = stream.Read<double>(Endianness.Little);
            BandScore = stream.Read<int>(Endianness.Little);
            BandStars = (StarAmount) stream.ReadByte();

            ReplayName = ConstructReplayName(SongName, ArtistName, CharterName, in Date);

            if (ReplayVersion > 10)
            {
                int pauseCount = stream.Read<int>(Endianness.Little);
                Pauses = new PauseInfo[pauseCount];
                for (int i = 0; i < pauseCount; i++)
                {
                    Pauses[i] = new PauseInfo(ref stream, ReplayVersion);
                }
            }
            else
            {
                Pauses = Array.Empty<PauseInfo>();
            }

            if (ReplayVersion >= 18)
            {
                CensorshipEnabled = stream.ReadBoolean();
            }

            int statCount = stream.Read<int>(Endianness.Little);
            Stats = new ReplayStats[statCount];
            for (int i = 0; i < statCount; i++)
            {
                var mode = (GameMode) stream.ReadByte();
                Stats[i] = mode switch
                {
                    GameMode.FiveFretGuitar or
                    GameMode.SixFretGuitar => new GuitarReplayStats(ref stream, ReplayVersion),
                    GameMode.FourLaneDrums or
                    GameMode.FiveLaneDrums => new DrumsReplayStats(ref stream, ReplayVersion),
                    GameMode.ProKeys => new ProKeysReplayStats(ref stream, ReplayVersion),
                    GameMode.Vocals or GameMode.PartyVocals => new VocalsReplayStats(ref stream, ReplayVersion),
                    _ => throw new Exception($"Stats for {mode} not supported"),
                };
            }
        }

        public void Serialize(BinaryWriter writer)
        {
            writer.Write(ReplayIO.REPLAY_VERSIONS.CURRENT);
            writer.Write(EngineVersion);
            ReplayChecksum.Serialize(writer);

            writer.Write(SongName);
            writer.Write(ArtistName);
            writer.Write(CharterName);
            SongChecksum.Serialize(writer);
            writer.Write(Date.ToBinary());
            writer.Write(SongSpeed);
            writer.Write(ReplayLength);
            writer.Write(BandScore);
            writer.Write((byte) BandStars);

            writer.Write(Pauses.Length);
            foreach (var pause in Pauses)
            {
                pause.Serialize(writer);
            }

            writer.Write(CensorshipEnabled);

            writer.Write(Stats.Length);
            foreach (var stat in Stats)
            {
                stat.Serialize(writer);
            }
        }

        // Remove invalid characters from the replay name
        private static readonly Regex ReplayNameRegex = new("[<>:\"/\\|?*]", RegexOptions.Compiled);
        public static string ConstructReplayName(string song, string artist, string charter, in DateTime date)
        {
            var strippedSong = ReplayNameRegex.Replace(RichTextUtils.StripRichTextTags(song), "");
            var strippedArtist = ReplayNameRegex.Replace(RichTextUtils.StripRichTextTags(artist), "");
            var strippedCharter = ReplayNameRegex.Replace(RichTextUtils.StripRichTextTags(charter), "");

            return $"{strippedArtist}-{strippedSong}-{strippedCharter}-{date:yy-MM-dd-HH-mm-ss}";
        }
    }
}
