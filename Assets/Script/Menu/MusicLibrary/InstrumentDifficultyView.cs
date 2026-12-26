using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;
using YARG.Core;
using YARG.Helpers.Extensions;
using YARG.Settings;

namespace YARG.Menu.MusicLibrary
{
    public class InstrumentDifficultyView : MonoBehaviour
    {
        private static readonly Dictionary<string, Sprite> SpriteCache = new();

        [SerializeField]
        private Image _instrumentIcon;

        [SerializeField]
        private Image _difficultyIcon;

        [SerializeField]
        private TextMeshProUGUI _percentText;

        private static readonly Color FC_GOLD = new(1, 208 / 255f, 41 / 255f);


        public static float GetDisplayWidth(bool showPercent) =>
            !showPercent ? 70f : SettingsManager.Settings.ShowPercentDecimals.Value ? 150f : 130f;

        public void SetInfo(ViewType.ScoreInfo scoreInfo)
        {
            _difficultyIcon.enabled = true;
            // Set width
            var rect = GetComponent<RectTransform>();
            var length = GetDisplayWidth(true);
            rect.sizeDelta = new Vector2(x: length, y: rect.sizeDelta.y);

            // Set instrument icon
            _instrumentIcon.sprite = GetSprite($"InstrumentIcons[{scoreInfo.Instrument.ToResourceName()}]");

            // Set difficulty icon
            _difficultyIcon.sprite = GetSprite($"DifficultyIcons[{scoreInfo.Difficulty.ToString()}]");

            // Set percent value
            if (SettingsManager.Settings.ShowPercentDecimals.Value)
            {
                var percent = Mathf.Floor(scoreInfo.Percent * 1000f) / 10f;
                _percentText.text = $"{percent:0.0}%";
            }
            else
            {
                _percentText.text = $"{Mathf.FloorToInt(scoreInfo.Percent * 100f)}%";
            }

            _percentText.color = scoreInfo.IsFc ? FC_GOLD : Color.white;
        }

        public void SetUnplayedInfo(Instrument instrument)
        {
            var rect = GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(
                x: GetDisplayWidth(true),
                y: rect.sizeDelta.y);
            _instrumentIcon.sprite = GetSprite($"InstrumentIcons[{instrument.ToResourceName()}]");
            _difficultyIcon.enabled = false;
            _percentText.text = "—";
            _percentText.color = Color.white;
        }

        public void SetHeaderMode(bool headerMode, bool showPercent = true)
        {
            // Header FC badges only need the overlapping instrument/difficulty circles.
            // Keep the backing object active because it also owns the difficulty icon.
            showPercent &= !headerMode;
            _difficultyIcon.transform.parent.GetComponent<Image>().enabled = showPercent;
            _percentText.gameObject.SetActive(showPercent);

            if (!showPercent)
            {
                var rect = GetComponent<RectTransform>();
                rect.sizeDelta = new Vector2(GetDisplayWidth(false), rect.sizeDelta.y);
            }
        }

        private static Sprite GetSprite(string assetKey)
        {
            if (!SpriteCache.TryGetValue(assetKey, out var sprite))
            {
                SpriteCache[assetKey] = sprite = Addressables.LoadAssetAsync<Sprite>(assetKey).WaitForCompletion();
            }

            return sprite;
        }
    }
}
