using System.Linq;
using YARG.Core;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Filters;
using YARG.Menu.ProfileList;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Puts a card into the right phase for the open mode and its player's instrument: picking an instrument,
    /// waiting for a microphone, sitting out, or playing with its difficulty and modifier options collected.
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

            if (card.Player.IsMissingMicrophone && _rules.Instruments.Contains(Instrument.PartyVocals))
            {
                card.Reset(CardReadiness.Open, CardPhase.NeedsMicrophone);
                return;
            }

            OpenInstrumentChoice(card);
        }

        public bool StartWithChosenProfile(CardModel card)
        {
            GameModeSwitch.SyncToController(card.Player);
            if (!GameModeSwitch.IsControllerlessClickJoin(card))
            {
                Initialize(card);
                return false;
            }

            var profile = card.Player.Profile;
            GameModeSwitch.Set(card.Player, GameMode.Vocals);
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, GameMode.Vocals);
            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            if (_rules.IsEverywhere)
            {
                Initialize(card);
                return true;
            }

            profile.RestoreSavedModifiers();
            CollectOptionsAndPlay(card);
            return true;
        }

        public bool ChangeInputMode(CardModel card, GameMode mode)
        {
            var profile = card.Player.Profile;
            if (profile.GameMode == mode)
            {
                return false;
            }

            card.RememberModeBeforeVocals(mode);
            GameModeSwitch.Set(card.Player, mode);
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, mode);

            if (!_rules.IsEverywhere)
            {
                if (TryAutoSelectInstrument(card) || card.Player.IsMissingMicrophone)
                {
                    CollectOptions(card);
                }
                else if (card.HasChosenInstrument)
                {
                    OpenInstrumentChoice(card);
                }
            }

            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            return true;
        }

        public bool FinishMicrophoneSetup(CardModel card)
        {
            var fallback = card.TakeModeBeforeVocals();
            if (card.Player.Profile.GameMode != GameMode.Vocals)
            {
                return false;
            }

            if (!card.Player.DeviceInfo.HasMicrophoneAssigned && fallback.HasValue)
            {
                ReturnFromVocals(card, fallback.Value);
            }
            else if (!_rules.IsEverywhere)
            {
                bool autoSelected = TryAutoSelectInstrument(card);
                if (card.Phase == CardPhase.NeedsMicrophone)
                {
                    CollectOptionsAndPlay(card);
                }
                else if (autoSelected)
                {
                    CollectOptions(card);
                }
            }

            return true;
        }

        public void CollectOptionsAndPlay(CardModel card)
        {
            CollectOptions(card);
            card.Reset(CardReadiness.Open, CardPhase.Playing);
        }

        private void ReturnFromVocals(CardModel card, VocalsFallback fallback)
        {
            var profile = card.Player.Profile;
            GameModeSwitch.Set(card.Player, fallback.Mode);
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, fallback.Mode);
            profile.CurrentInstrument = fallback.Instrument;
            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            if (_rules.IsEverywhere)
            {
                return;
            }

            if (TryAutoSelectInstrument(card))
            {
                CollectOptionsAndPlay(card);
            }
            else
            {
                OpenInstrumentChoice(card);
            }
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
            PlayerSelectionRules.CollectPossibleDifficulties(profile, _rules.Song?.Songs, card.Difficulties);
        }

        private bool TryAutoSelectInstrument(CardModel card)
        {
            var profile = card.Player.Profile;
            foreach (var candidate in new[] { profile.PreferredInstrument, profile.CurrentInstrument })
            {
                if (!_rules.Instruments.Contains(candidate) || !_rules.CanPickInstrument(
                        card: card,
                        instrument: candidate,
                        canGetMicrophone: false))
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
