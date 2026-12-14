using System.Linq;
using YARG.Core;
using YARG.Menu.DifficultySelect;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Brings a card into its starting state for a session: collapsed in everywhere mode, sitting out when locked,
    /// playing with its saved instrument auto-selected, or picking an instrument first. Also collects the song
    /// options a playing card can choose from. <see cref="StartWithChosenProfile"/> returns true only for a
    /// controllerless click-join — the path that forces vocals — so the session can refresh vocal cards.
    /// </summary>
    internal static class CardInitializer
    {
        public static void Initialize(CardState card, InstrumentRules rules)
        {
            if (rules.IsEverywhere)
            {
                card.Reset(Readiness.Collapsed, Phase.Playing);
                return;
            }

            card.Player.Profile.RestoreSavedModifiers();

            if (rules.IsLocked(CardInfo.For(card)))
            {
                card.Reset(Readiness.Open, Phase.SittingOut);
                return;
            }

            if (TryAutoSelectInstrument(card, rules))
            {
                CollectOptionsAndPlay(card, rules);
                return;
            }

            OpenInstrumentChoice(card, rules);
        }

        public static bool StartWithChosenProfile(CardState card, InstrumentRules rules)
        {
            GameModeSwitch.SyncToController(card.Player);

            bool isControllerlessClickJoin = card.IsControllerlessClickJoin;
            if (!isControllerlessClickJoin)
            {
                Initialize(card, rules);
                return false;
            }

            GameModeSwitch.Switch(card.Player, GameMode.Vocals);
            GameModeSwitch.AnnouncePartChanged(card.Player.Profile);

            if (rules.IsEverywhere)
            {
                Initialize(card, rules);
                return true;
            }

            card.Player.Profile.RestoreSavedModifiers();
            CollectOptionsAndPlay(card, rules);
            return true;
        }

        public static void CollectOptionsAndPlay(CardState card, InstrumentRules rules)
        {
            CollectOptions(card, rules);
            card.Reset(Readiness.Open, Phase.Playing);
        }

        public static void OpenInstrumentChoice(CardState card, InstrumentRules rules)
        {
            if (rules.HasPickableInstrument(CardInfo.For(card)))
            {
                card.Reset(Readiness.Open, Phase.PickingInstrument);
                return;
            }

            CollectOptionsAndPlay(card, rules);
        }

        public static void CollectOptions(CardState card, InstrumentRules rules)
        {
            var profile = card.Player.Profile;
            var options = new CollectedOptions();
            options.ExcusableModifiers =
                PlayerSelectionRules.CollectPossibleModifiers(profile, options.Modifiers);
            PlayerSelectionRules.CollectPossibleDifficulties(profile, rules.Song.Songs, options.Difficulties);
            card.ReplaceOptions(options);
        }

        public static bool TryAutoSelectInstrument(CardState card, InstrumentRules rules)
        {
            var profile = card.Player.Profile;
            var candidates = new[] { profile.PreferredInstrument, profile.CurrentInstrument };

            foreach (var candidate in candidates)
            {
                if (!rules.SongInstruments.Contains(candidate))
                {
                    continue;
                }

                if (!rules.IsPickable(CardInfo.For(card), candidate))
                {
                    continue;
                }

                profile.CurrentInstrument = candidate;
                return true;
            }

            return false;
        }
    }
}
