using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;
using YARG.Scores;
using YARG.Settings;

namespace YARG.Menu.ScoreScreen
{
    public enum LeaderboardHighlight
    {
        None,
        OtherPlayer,
        CardOwner
    }

    public class LeaderboardRow : MonoBehaviour
    {
        [SerializeField]
        private Image _highlight;
        [SerializeField]
        private HorizontalGradientEffect _highlightGradient;
        [SerializeField]
        private TextMeshProUGUI _nameLabel;
        [SerializeField]
        private Image _badgePill;
        [SerializeField]
        private Image _difficultyIcon;
        [SerializeField]
        private TextMeshProUGUI _percentLabel;
        [SerializeField]
        private TextMeshProUGUI _scoreLabel;

        [Space]
        [SerializeField]
        private Color _ownerColor;
        [SerializeField]
        private Color _otherPlayerColor;
        [SerializeField]
        private Color _fullComboColor;

        [Space]
        [SerializeField]
        private Color _gradientLeft;
        [SerializeField]
        private Color _gradientRight;
        [SerializeField]
        private Color _fullComboGradientLeft;
        [SerializeField]
        private Color _fullComboGradientRight;

        public TextMeshProUGUI PercentLabel => _percentLabel;
        public TextMeshProUGUI ScoreLabel => _scoreLabel;

        public void Initialize(LeaderboardEntryRecord entry, int rank, LeaderboardHighlight highlight)
        {
            _nameLabel.text = $"{rank}. {entry.PlayerName}";
            _percentLabel.text = FormatPercent(entry.GetPercent());
            _scoreLabel.text = entry.Score.ToString("N0");
            _difficultyIcon.sprite = Addressables
                .LoadAssetAsync<Sprite>($"DifficultyIcons[{entry.Difficulty}]")
                .WaitForCompletion();

            bool isCardOwner = highlight == LeaderboardHighlight.CardOwner;
            _highlight.enabled = isCardOwner;
            _badgePill.enabled = isCardOwner;

            if (isCardOwner)
            {
                HighlightCardOwner(entry.IsFc);
                return;
            }

            if (highlight == LeaderboardHighlight.OtherPlayer)
            {
                HighlightText(_otherPlayerColor);
            }

            if (entry.IsFc)
            {
                _percentLabel.color = _fullComboColor;
                _percentLabel.fontWeight = FontWeight.Regular;
            }
        }

        public static string FormatPercent(float percent)
        {
            if (SettingsManager.Settings.ShowPercentDecimals.Value)
            {
                float rounded = Mathf.Floor(percent * 1000f) / 10f;
                return $"{rounded:0.0}%";
            }

            return $"{Mathf.FloorToInt(percent * 100f)}%";
        }

        private void HighlightCardOwner(bool isFullCombo)
        {
            if (isFullCombo)
            {
                HighlightText(_fullComboColor);
                _highlightGradient.SetColors(_fullComboGradientLeft, _fullComboGradientRight);
            }
            else
            {
                HighlightText(_ownerColor);
                _highlightGradient.SetColors(_gradientLeft, _gradientRight);
            }
        }

        private void HighlightText(Color color)
        {
            foreach (var label in new[] { _nameLabel, _percentLabel, _scoreLabel })
            {
                label.color = color;
                label.fontWeight = FontWeight.SemiBold;
            }
        }
    }
}
