using System.Linq;
using YARG.Core;
using YARG.Menu.DifficultySelect;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Puts a card into the right phase for the open mode and its player's instrument: picking an instrument,
    /// sitting out, or playing with its difficulty and modifier options collected.
    /// Built fresh for each use from <see cref="OvershellRules"/>; the session raises any events afterwards.
    /// </summary>
    internal readonly struct CardPhaseRouter
    {
        private readonly OvershellRules _rules;

        public CardPhaseRouter(OvershellRules rules)
        {
            _rules = rules;
        }

        public void Initialize(CardModel card)
        {
            if (_rules.IsEverywhere)
            {
                card.Reset(CardReadiness.Collapsed, CardPhase.Playing);
                return;
            }

            card.Player.Profile.RestoreSavedModifiers();
            if (_rules.IsLocked(card))
            {
                card.Reset(CardReadiness.Open, CardPhase.SittingOut);
                return;
            }

            if (TryAutoSelectInstrument(card))
            {
                CollectOptionsAndPlay(card);
                return;
            }

            OpenInstrumentChoice(card);
        }

        public bool StartWithChosenProfile(CardModel card)
        {
            GameModeSwitch.SyncToController(card.Player);
            if (!card.IsControllerlessClickJoin)
            {
                Initialize(card);
                return false;
            }

            GameModeSwitch.Switch(card.Player, GameMode.Vocals);
            GameModeSwitch.AnnouncePartChanged(card.Player.Profile);
            if (_rules.IsEverywhere)
            {
                Initialize(card);
                return true;
            }

            card.Player.Profile.RestoreSavedModifiers();
            CollectOptionsAndPlay(card);
            return true;
        }

        public bool ChangeInputMode(CardModel card, GameMode mode)
        {
            if (!GameModeSwitch.Switch(card.Player, mode))
            {
                return false;
            }

            if (!_rules.IsEverywhere)
            {
                if (TryAutoSelectInstrument(card))
                {
                    CollectOptions(card);
                }
                else if (card.HasChosenInstrument)
                {
                    OpenInstrumentChoice(card);
                }
            }

            GameModeSwitch.AnnouncePartChanged(card.Player.Profile);
            return true;
        }

        public bool FinishMicrophoneSetup(CardModel card)
        {
            if (card.Player.Profile.GameMode != GameMode.Vocals)
            {
                return false;
            }

            if (!_rules.IsEverywhere && TryAutoSelectInstrument(card))
            {
                CollectOptions(card);
            }

            return true;
        }

        public void CollectOptionsAndPlay(CardModel card)
        {
            CollectOptions(card);
            card.Reset(CardReadiness.Open, CardPhase.Playing);
        }

        private void OpenInstrumentChoice(CardModel card)
        {
            if (_rules.HasPickableInstrument(card))
            {
                card.Reset(CardReadiness.Open, CardPhase.PickingInstrument);
                return;
            }

            CollectOptionsAndPlay(card);
        }

        private void CollectOptions(CardModel card)
        {
            var profile = card.Player.Profile;
            card.ExcusableModifiers = PlayerSelectionRules.CollectPossibleModifiers(profile, card.Modifiers);
            PlayerSelectionRules.CollectPossibleDifficulties(profile, _rules.Song.Songs, card.Difficulties);
        }

        private bool TryAutoSelectInstrument(CardModel card)
        {
            var profile = card.Player.Profile;
            foreach (var candidate in new[] { profile.PreferredInstrument, profile.CurrentInstrument })
            {
                if (!_rules.Instruments.Contains(candidate) || !_rules.CanPickInstrument(card, candidate))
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
