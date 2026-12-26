using System;
using YARG.Core;
using YARG.Core.Game;
using YARG.Player;
using YARG.Scores;
using YARG.Settings;

namespace YARG.Menu.MusicLibrary
{
    internal readonly struct ScoreContext : IEquatable<ScoreContext>
    {
        public readonly Guid ProfileId;
        public readonly Instrument Instrument;
        public readonly Difficulty Difficulty;
        public readonly int HumanPlayerCount;
        public readonly int PlayerSelectionHash;
        public readonly int ScoreRevision;
        public readonly HighScoreHistoryMode HighScoreHistoryMode;

        private ScoreContext(
            Guid profileId,
            Instrument instrument,
            Difficulty difficulty,
            int humanPlayerCount,
            int playerSelectionHash,
            int scoreRevision,
            HighScoreHistoryMode highScoreHistoryMode)
        {
            ProfileId = profileId;
            Instrument = instrument;
            Difficulty = difficulty;
            HumanPlayerCount = humanPlayerCount;
            PlayerSelectionHash = playerSelectionHash;
            ScoreRevision = scoreRevision;
            HighScoreHistoryMode = highScoreHistoryMode;
        }

        public static ScoreContext Capture()
        {
            YargProfile firstProfile = null;
            var humanPlayerCount = 0;
            var playerSelectionHash = 17;
            foreach (var player in PlayerContainer.Players)
            {
                var profile = player.Profile;
                if (profile.IsBot)
                {
                    continue;
                }

                firstProfile ??= profile;
                humanPlayerCount++;
                playerSelectionHash = playerSelectionHash * 31 + profile.Id.GetHashCode();
                playerSelectionHash = playerSelectionHash * 31 + (int) profile.CurrentInstrument;
                playerSelectionHash = playerSelectionHash * 31 + (int) profile.CurrentDifficulty;
                playerSelectionHash = playerSelectionHash * 31 + (int) profile.GameMode;
            }

            return new ScoreContext(
                profileId: firstProfile?.Id ?? Guid.Empty,
                instrument: firstProfile?.CurrentInstrument ?? Instrument.FiveFretGuitar,
                difficulty: firstProfile?.CurrentDifficulty ?? Difficulty.Expert,
                humanPlayerCount: humanPlayerCount,
                playerSelectionHash: playerSelectionHash,
                scoreRevision: ScoreContainer.Revision,
                highScoreHistoryMode: SettingsManager.Settings.HighScoreHistory);
        }

        public bool Equals(ScoreContext other)
        {
            return ProfileId == other.ProfileId &&
                Instrument == other.Instrument &&
                Difficulty == other.Difficulty &&
                HumanPlayerCount == other.HumanPlayerCount &&
                PlayerSelectionHash == other.PlayerSelectionHash &&
                ScoreRevision == other.ScoreRevision &&
                HighScoreHistoryMode == other.HighScoreHistoryMode;
        }
    }
}
