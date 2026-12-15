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
            var setup = rules.ChooseInitialSetup(CardInfo.For(card));
            if (setup.Options != null)
            {
                card.ReplaceOptions(setup.Options);
            }

            card.Reset(setup.Readiness, setup.Phase);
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
            var options = rules.CollectOptions(
                CardInfo.For(card),
                card.Player.Profile.CurrentInstrument);
            card.ReplaceOptions(options);
        }

        public static bool TryAutoSelectInstrument(CardState card, InstrumentRules rules) =>
            rules.AutoSelectedInstrument(CardInfo.For(card)).HasValue;
    }
}
