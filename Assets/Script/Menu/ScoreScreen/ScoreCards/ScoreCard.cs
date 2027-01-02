using System;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;
using YARG.Helpers.Extensions;
using YARG.Core.Engine;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Gameplay.HUD;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Player;
using YARG.Settings;

namespace YARG.Menu.ScoreScreen
{
    public abstract class ScoreCard<T> : MonoBehaviour, IScoreCard<T> where T : BaseStats
    {
        [SerializeField]
        private ModifierIcon _modifierIconPrefab;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _accuracyPercent;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _playerName;
        [SerializeField]
        private TextMeshProUGUI _instrument;
        [SerializeField]
        private TextMeshProUGUI _difficulty;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _score;
        [SerializeField]
        private StarView _starView;
        [SerializeField]
        private DifficultyRing _difficultyRing;
        [SerializeField]
        private Transform _modifierIconContainer;

        [Space]
        [SerializeField]
        protected Image _instrumentIcon;

        [Space]
        [SerializeField]
        private GameObject _tagGameObject;
        [SerializeField]
        private TextMeshProUGUI _tagText;

        [Space]
        [SerializeField]
        private ScrollRect _statsRect;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _notesHit;
        [SerializeField]
        private TextMeshProUGUI _maxStreak;
        [SerializeField]
        private GameObject _notesMissedContainer;
        [SerializeField]
        private TextMeshProUGUI _notesMissed;
        [SerializeField]
        private TextMeshProUGUI _starpowerPhrases;
        [SerializeField]
        private TextMeshProUGUI _averageMultiplier;
        [SerializeField]
        private TextMeshProUGUI _bandBonusScore;
        [SerializeField]
        protected TextMeshProUGUI _averageOffset;
        [SerializeField]
        private TextMeshProUGUI _starPowerActivations;
        [SerializeField]
        private TextMeshProUGUI _timeInStarPower;

        [SerializeField]
        private RectTransform _advancedStatsRect;
        [SerializeField]
        private RectTransform _basicStatsRect;

        [SerializeField]
        private ColoredPillElement _enginePresetTag;
        [SerializeField]
        private ColoredPillElement _modifiersUsedTag;
        [SerializeField]
        private GameObject _modifiersUsedContainer;
        [SerializeField]
        private GameObject _modifiersUsedSeparator;


        private ScoreCardColorizer _colorizer;
        private OffsetHistogram _histogram;

        protected bool  IsHighScore;
        protected T     Stats;
        protected bool  IsReplay;

        public YargPlayer Player { get; private set; }

        private void Awake()
        {
            _colorizer = GetComponent<ScoreCardColorizer>();
        }

        public void Initialize(bool isHighScore, YargPlayer player, T stats, bool isReplay)
        {
            IsHighScore = isHighScore;
            Player = player;
            Stats = stats;
            IsReplay  = isReplay;
        }

        public virtual void SetCardContents()
        {
            _playerName.text = Player.Profile.Name;

            _instrument.text = Player.VocalSession?.EffectiveSelection.ToLocalizedName()
                ?? Player.Profile.CurrentInstrument.ToLocalizedName();
            _difficulty.text = Player.Profile.CurrentDifficulty.ToDisplayName();

            if (_difficultyRing != null)
            {
                var chartInstrument = Player.VocalSession?.SourceInstrument ?? Player.Profile.CurrentInstrument;
                _difficultyRing.SetInfo(chartInstrument.ToResourceName(), chartInstrument,
                    GlobalVariables.State.CurrentSong[chartInstrument]);
            }

            // Set percent
            if (SettingsManager.Settings.ShowPercentDecimals.Value)
            {
                var percent = Mathf.Floor(Stats.Percent * 1000f) / 10f;
                _accuracyPercent.text = $"{percent:0.0}%";
            }
            else
            {
                _accuracyPercent.text = $"{Mathf.FloorToInt(Stats.Percent * 100f)}%";
            }

            // Set background and foreground colors
            if (Player.Profile.IsBot)
            {
                _colorizer.SetCardColor(ScoreCardColorizer.ScoreCardColor.Gray);
                ShowTag("Bot");
            }
            else if (IsReplay)
            {
                if (Stats.IsFullCombo)
                {
                    _colorizer.SetCardColor(ScoreCardColorizer.ScoreCardColor.Gold);
                }
                else
                {
                    _colorizer.SetCardColor(ScoreCardColorizer.ScoreCardColor.Blue);
                }

                ShowTag("Replay");
            }
            else if (Stats.IsFullCombo)
            {
                _colorizer.SetCardColor(ScoreCardColorizer.ScoreCardColor.Gold);
                ShowTag("Full Combo");
            }
            else if (IsHighScore)
            {
                _colorizer.SetCardColor(ScoreCardColorizer.ScoreCardColor.Blue);
                ShowTag("High Score");
            }
            else if (!GlobalVariables.State.IsReplay)
            {
                _colorizer.SetCardColor(ScoreCardColorizer.ScoreCardColor.Blue);
                ShowTag(SettingsManager.Settings.NoFail.Value != NoFailMode.Off ? "Completed" : "Cleared");
            }
            else
            {
                _colorizer.SetCardColor(ScoreCardColorizer.ScoreCardColor.Blue);
                _tagGameObject.SetActive(false);
            }

            _score.text = Stats.TotalScore.ToString("N0");
            _starView.SetStars((int) Stats.Stars);

            _notesHit.text = $"{ColorizePrimary(Stats.NotesHit)} / {ColorizeSecondary(Stats.TotalNotes)}";
            _maxStreak.text = ColorizePrimary(Stats.MaxCombo);
            _notesMissed.text = ColorizePrimary("-" + Stats.NotesMissed);
            _notesMissedContainer.gameObject.SetActive(Stats.NotesMissed != 0);
            _starpowerPhrases.text = $"{ColorizePrimary(Stats.StarPowerPhrasesHit)} / " +
                $"{ColorizeSecondary(Stats.TotalStarPowerPhrases)}";
            _averageMultiplier.text = ColorizePrimary(Stats.AverageMultiplier.ToString("0.00"));
            _bandBonusScore.text = ColorizePrimary(Stats.BandBonusScore.ToString("N0"));
            _averageOffset.text = $"{ColorizePrimary(Math.Round(Stats.GetAverageOffset() * 1000, MidpointRounding.AwayFromZero))} {ColorizeSecondary("ms")}";
            _starPowerActivations.text = ColorizePrimary(Stats.StarPowerActivationCount);
            string timeInStarPower = TimeSpan.FromSeconds(Stats.TimeInStarPower).ToString(@"m\:ss");
            _timeInStarPower.text = ColorizePrimary(timeInStarPower);
            BuildOffsetHistogram();

            // Set engine preset tag
            var enginePresetId = Player.EnginePreset.Id;
            if (enginePresetId == EnginePreset.Default.Id)
            {
                _enginePresetTag.SetValues(Localize.Key("Settings.PresetSetting.EnginePreset.DefaultEngines.DefaultEngine"),
                    ColoredPillElement.ColoredPillPreset.White);
            }
            else if (enginePresetId == EnginePreset.Casual.Id)
            {
                _enginePresetTag.SetValues(Localize.Key("Settings.PresetSetting.EnginePreset.DefaultEngines.CasualEngine"),
                    ColoredPillElement.ColoredPillPreset.Purple);
            }
            else if (enginePresetId == EnginePreset.Precision.Id)
            {
                _enginePresetTag.SetValues(Localize.Key("Settings.PresetSetting.EnginePreset.DefaultEngines.PrecisionEngine"),
                    ColoredPillElement.ColoredPillPreset.Yellow);
            }
            else if (enginePresetId == EnginePreset.SoloTaps.Id)
            {
                _enginePresetTag.SetValues(Localize.Key("Settings.PresetSetting.EnginePreset.DefaultEngines.SoloTapsEngine"),
                    ColoredPillElement.ColoredPillPreset.White);
            }
            else
            {
                _enginePresetTag.SetValues(Localize.Key("Settings.PresetSetting.EnginePreset.DefaultEngines.CustomEnginePreset"),
                    ColoredPillElement.ColoredPillPreset.SoftRed);
            }

            // Set engine preset icons
            ModifierIcon.SpawnEnginePresetIcons(_modifierIconPrefab, _modifierIconContainer,
                Player.EnginePreset, Player.Profile.GameMode);

            // Set modifier icons
            bool nonEngineModifiersUsed = false;
            foreach (var modifier in EnumExtensions<Modifier>.Values)
            {
                if (modifier == Modifier.None) continue;

                if (!Player.Profile.IsModifierActive(modifier)) continue;

                var icon = Instantiate(_modifierIconPrefab, _modifierIconContainer);
                icon.InitializeForModifier(modifier);

                nonEngineModifiersUsed = true;
            }

            // Set player/instrument sprite
            if (Player.Profile.Avatar == null)
            {
                _instrumentIcon.sprite = GetInstrumentSprite();
                _instrumentIcon.transform.localScale = Vector3.one;
            }
            else
            {
                _instrumentIcon.sprite = Player.Profile.Avatar.ToSprite();
                _instrumentIcon.transform.localScale = new Vector3(1f, -1f);
            }

            bool anyModifiersUsed = _modifierIconContainer.childCount > 0;
            _modifiersUsedTag.gameObject.SetActive(nonEngineModifiersUsed);
            _modifiersUsedContainer.gameObject.SetActive(anyModifiersUsed);
            _modifiersUsedSeparator.gameObject.SetActive(anyModifiersUsed);
        }

        private void BuildOffsetHistogram()
        {
            var samples = Stats.GetOffsetSamples();
            if (samples.Count == 0 || !TryGetHistogramSection(out var sectionContainer, out int insertIndex))
            {
                _histogram?.SetActive(false);
                return;
            }

            _histogram ??= new OffsetHistogram(_averageOffset);
            _histogram.Show(sectionContainer, insertIndex, samples, _colorizer.CurrentColor);
        }

        private bool TryGetHistogramSection(out Transform sectionContainer, out int insertIndex)
        {
            sectionContainer = null;
            insertIndex = 0;

            if (_statsRect == null || _statsRect.content == null || _averageOffset == null)
            {
                return false;
            }

            var averageOffsetRow = _averageOffset.transform.parent;
            if (averageOffsetRow == null)
            {
                return false;
            }

            sectionContainer = averageOffsetRow.parent == null ? _statsRect.content : averageOffsetRow.parent;
            insertIndex = averageOffsetRow.GetSiblingIndex();
            return true;
        }

        private void ShowTag(string tagText)
        {
            _tagGameObject.SetActive(true);
            _tagText.text = tagText;
        }

        protected string ColorizePrimary(object s)
        {
            return $"<font-weight=600><color=#FFFFFF>{s}</color></font-weight>";
        }

        private string ColorizeSecondary(object s)
        {
            return $"<font-weight=500><color=#7D7DA3>{s}</color></font-weight>";
        }

        public void ScrollStats(float delta)
        {
            _statsRect.MoveVerticalInUnits(delta);
        }

        protected void ScrollStatsToTop()
        {
            _statsRect.verticalNormalizedPosition = 1f;
        }

        public virtual void SetAdvancedStatsShown(bool showAdvanced)
        {
            _advancedStatsRect.gameObject.SetActive(showAdvanced);
            _basicStatsRect.gameObject.SetActive(!showAdvanced);
            ScrollStatsToTop();
        }

        public abstract Sprite GetInstrumentSprite();
    }

    public interface IScoreCard<out T> where T : BaseStats
    {
        YargPlayer Player { get; }
        void ScrollStats(float delta);
        void SetCardContents();
        void SetAdvancedStatsShown(bool showAdvanced);
        Sprite GetInstrumentSprite();
    }
}
