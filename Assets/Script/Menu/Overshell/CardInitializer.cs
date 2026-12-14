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
        public static void Initialize(CardModel card, OvershellRules rules)
        {
            if (rules.IsEverywhere)
            {
                card.Reset(CardReadiness.Collapsed, CardPhase.Playing);
                return;
            }

            card.Player.Profile.RestoreSavedModifiers();

            if (rules.IsLocked(card))
            {
                card.Reset(CardReadiness.Open, CardPhase.SittingOut);
                return;
            }

            if (TryAutoSelectInstrument(card, rules))
            {
                CollectOptionsAndPlay(card, rules);
                return;
            }

            OpenInstrumentChoice(card, rules);
        }

        public static bool StartWithChosenProfile(CardModel card, OvershellRules rules)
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

        public static void CollectOptionsAndPlay(CardModel card, OvershellRules rules)
        {
            CollectOptions(card, rules);
            card.Reset(CardReadiness.Open, CardPhase.Playing);
        }

        public static void OpenInstrumentChoice(CardModel card, OvershellRules rules)
        {
            if (rules.HasPickableInstrument(card))
            {
                card.Reset(CardReadiness.Open, CardPhase.PickingInstrument);
                return;
            }

            CollectOptionsAndPlay(card, rules);
        }

        public static void CollectOptions(CardModel card, OvershellRules rules)
        {
            var profile = card.Player.Profile;
            card.ExcusableModifiers = PlayerSelectionRules.CollectPossibleModifiers(profile, card.Modifiers);
            PlayerSelectionRules.CollectPossibleDifficulties(profile, rules.Song.Songs, card.Difficulties);
        }

        public static bool TryAutoSelectInstrument(CardModel card, OvershellRules rules)
        {
            var profile = card.Player.Profile;
            var candidates = new[] { profile.PreferredInstrument, profile.CurrentInstrument };

            foreach (var candidate in candidates)
            {
                if (!rules.Instruments.Contains(candidate))
                {
                    continue;
                }

                if (!rules.CanPickInstrument(card, candidate))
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
