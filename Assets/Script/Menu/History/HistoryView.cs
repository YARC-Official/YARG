using System.Collections.Generic;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Replays;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.ListMenu;
using YARG.Scores;

namespace YARG.Menu.History
{
    public class HistoryView : ViewObject<ViewType>
    {
        [Space]
        [SerializeField]
        private GameObject _fullContainer;
        [SerializeField]
        private RectTransform _songLabels;

        [Space]
        [SerializeField]
        private GameObject _scoreContainer;
        [SerializeField]
        private TextMeshProUGUI _bandScore;
        [SerializeField]
        private StarView _starView;
        [SerializeField]
        private GameObject _instrumentsContainer;
        [SerializeField]
        private Image[] _instrumentIcons;
        [SerializeField]
        private TextMeshProUGUI _additionalInstrumentsText;
        [SerializeField]
        private ColoredPillElement _replayVersionPill;

        public void OnClick()
        {
            ViewType.ViewClick();
        }

        public override void Show(bool selected, ViewType viewType)
        {
            ShowRow(selected, viewType, compact: false);
        }

        internal void ShowCompact(ViewType viewType)
        {
            ShowRow(false, viewType, compact: true);
        }

        private void ShowRow(bool selected, ViewType viewType, bool compact)
        {
            base.Show(selected, viewType);

            if (compact)
            {
                bool isCategory = viewType is CategoryViewType;
                _songLabels.gameObject.SetActive(isCategory);
                _songLabels.offsetMin = new Vector2(16, 0);
                _songLabels.offsetMax = new Vector2(-12, 0);
                SetIcon(null);

                var score = (RectTransform) _scoreContainer.transform;
                score.anchorMin = score.anchorMax = new Vector2(1, 0.5f);
                score.anchoredPosition = new Vector2(-12, 0);
                score.localScale = Vector3.one * 0.82f;

                var instruments = (RectTransform) _instrumentsContainer.transform;
                instruments.anchoredPosition = new Vector2(-405, 0);
                instruments.localScale = Vector3.one * 0.65f;
            }

            // Adjust height based on what is displayed
            if (viewType is CategoryViewType)
            {
                gameObject.GetComponent<RectTransform>().SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 70);
            }
            else
            {
                gameObject.GetComponent<RectTransform>().SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 105);
            }

            var replay = compact ? null : viewType as ReplayViewType;
            replay?.LoadReplay();
            var replayVersion = replay?.ReplayVersion;
            var engineVersion = replay?.EngineVersion;
            _replayVersionPill.gameObject.SetActive(replayVersion.HasValue && engineVersion.HasValue);
            if (replayVersion.HasValue && engineVersion.HasValue)
            {
                var version = replayVersion.Value;
                bool isLatestVersion = false;
                // In theory, the default preset should never be used here, but just in case
                var preset = ColoredPillElement.ColoredPillPreset.White;

                if (version == ReplayIO.REPLAY_VERSIONS.CURRENT && engineVersion.Value == ReplayIO.ENGINE_VERSION)
                {
                    preset = ColoredPillElement.ColoredPillPreset.Green; // current format and engine
                    isLatestVersion = true;
                }
                else if (version >= ReplayIO.REPLAY_VERSIONS.DATA_MIN && version <= ReplayIO.REPLAY_VERSIONS.CURRENT)
                {
                    preset = ColoredPillElement.ColoredPillPreset.Yellow; // playable, but format or engine differs
                }
                else if (version >= ReplayIO.REPLAY_VERSIONS.METADATA_MIN)
                {
                    preset = ColoredPillElement.ColoredPillPreset.SoftRed; // metadata only
                }

                var key = $"Menu.History.ReplayVersions.{version}-{engineVersion.ToString()}";
                if (!LocalizationManager.TryGetLocalizedKey(key, out var text))
                {
                    // Fallback to "Current" if the replay version is the latest, otherwise fallback to "Unknown"
                    if (isLatestVersion)
                    {
                        text = Localize.Key("Menu.History.ReplayVersions.Current");
                    }
                    else
                    {
                        text = Localize.Key("Menu.History.ReplayVersions.Unknown");
                        preset = ColoredPillElement.ColoredPillPreset.Gray;
                    }
                }
                _replayVersionPill.SetValues(text, preset);
            }

            var gameInfo = viewType.GetGameInfo();

            // Show the stats
            if (gameInfo is not null)
            {
                _scoreContainer.SetActive(true);

                using var builder = ZString.CreateStringBuilder();
                builder.AppendFormat("<mspace=.5em>{0:N0}</mspace>", gameInfo.Value.BandScore);
                _bandScore.text = builder.ToString();
                _starView.SetStars(gameInfo.Value.BandStars);

                if (gameInfo.Value.PlayerScoreRecords is not null)
                {
                    _instrumentsContainer.SetActive(true);
                    PopulatePlayerInstrumentIcons(gameInfo.Value.PlayerScoreRecords);
                }
                else
                {
                    _instrumentsContainer.SetActive(false);
                }
            }
            else
            {
                _scoreContainer.SetActive(false);
                _instrumentsContainer.SetActive(false);
            }
        }

        private void PopulatePlayerInstrumentIcons(List<PlayerScoreRecord> playerScoreRecords)
        {
            /*
             - "Instrument Icons" on the HistoryView prefab is arranged visually as:
               [5][4][3][2][1 and 0]
             - If there are 5 players or fewer, display their icons in indices 1 to n
             - For 6+ players, display number of extra players in slot 0, then use slots 2-5
               to display the icons of the first 4 players
             */
            if (playerScoreRecords.Count <= 5)
            {
                _instrumentIcons[0].enabled = false;
                _additionalInstrumentsText.enabled = false;

                for (int i = 1; i <= 5; i++)
                {
                    if (i > playerScoreRecords.Count)
                    {
                        _instrumentIcons[i].enabled = false;
                    }
                    else
                    {
                        EnableInstrumentIcon(i, playerScoreRecords[i - 1].GetDisplayInstrument());
                    }
                }
            }
            else
            {
                _instrumentIcons[0].enabled = true;
                _instrumentIcons[1].enabled = false;
                _additionalInstrumentsText.enabled = true;
                _additionalInstrumentsText.text = "+" + (playerScoreRecords.Count - 4);

                for (int i = 2; i <= 5; i++)
                {
                    EnableInstrumentIcon(i, playerScoreRecords[i - 2].GetDisplayInstrument());
                }
            }
        }

        private void EnableInstrumentIcon(int idx, Instrument instrument)
        {
            var icon = Addressables.LoadAssetAsync<Sprite>($"InstrumentIcons[{instrument.ToResourceName()}]").WaitForCompletion();
            _instrumentIcons[idx].sprite = icon;
            _instrumentIcons[idx].enabled = true;
        }
    }
}
