using System;
using System.Linq;
using YARG.Core.Game;

namespace YARG.Career
{
    /// <summary>
    /// Development only: lets bots earn career credit, so a bot can play career songs unattended in tests.
    /// On with the launch argument <c>-career-bots-count</c>, or while the active band has a bot member.
    /// Always off in release builds.
    /// </summary>
    public static class CareerBotCredit
    {
        public const string LAUNCH_ARGUMENT = "-career-bots-count";

#if UNITY_EDITOR || DEVELOPMENT_BUILD || YARG_TEST_BUILD
        public const bool BOT_MEMBERS_ALLOWED = true;

        private static bool? _switch;
        private static int _testBandFrame = -1;
        private static bool _testBand;

        /// <summary>The launch argument alone, without the active band.</summary>
        public static bool Switch
        {
            get => _switch ??= Environment.GetCommandLineArgs().Contains(LAUNCH_ARGUMENT);
            set => _switch = value;
        }

        public static bool Enabled
        {
            get => Switch || ActiveBandHasBot();
            set => _switch = value;
        }

        // Asked many times while a menu draws; looked up once per frame.
        private static bool ActiveBandHasBot()
        {
            var frame = UnityEngine.Time.frameCount;
            if (frame == _testBandFrame)
            {
                return _testBand;
            }

            _testBandFrame = frame;
            _testBand = false;

            try
            {
                var careers = YARG.Scores.ScoreContainer.Careers;
                if (careers is not null && CareerBands.ActiveBand(careers) is { } band)
                {
                    _testBand = careers.GetBandMembers(band.Id)
                        .Any(id => YARG.Player.PlayerContainer.GetProfileById(id)?.IsBot == true);
                }
            }
            catch (Exception)
            {
            }

            return _testBand;
        }
#else
        public const bool BOT_MEMBERS_ALLOWED = false;

        public static bool Switch
        {
            get => false;
            set { }
        }

        public static bool Enabled
        {
            get => false;
            set { }
        }
#endif

        /// <summary>Only for career songs: quickplay and library setlists are never affected.</summary>
        public static bool BotsCount => Enabled && GlobalVariables.State.CurrentCareer is not null;

        public static bool CountsAsHuman(YargProfile profile) => !profile.IsBot || BotsCount;
    }
}
