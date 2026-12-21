using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Song;
using YARG.Core.Utility;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Overshell;
using YARG.Playlists;
using YARG.Song;

namespace YARG.Menu.DifficultySelect
{
    public class DifficultySelectMenu : MonoBehaviour
    {
        private const float MIN_SPEED_PERCENT = 10f;
        private const float MAX_SPEED_PERCENT = 5000f;
        private const float DEFAULT_SPEED_PERCENT = 100f;

        /// <summary>
        /// The saved song speed value
        /// </summary>
        private static float _songSpeed = 1f;

        [SerializeField]
        private TextMeshProUGUI _subHeader;
        [SerializeField]
        private DifficultyRing _difficultyRing;
        [SerializeField]
        private TMP_InputField _speedInput;
        [SerializeField]
        private TextMeshProUGUI _loadingPhrase;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _songTitleText;
        [SerializeField]
        private TextMeshProUGUI _artistText;
        [SerializeField]
        private Image _sourceIcon;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _headerText;

        private void OnEnable()
        {
            var state = GlobalVariables.State;
            var song = state.CurrentSong;

            string subHeaderKey = state.IsPractice ? "Practice" : "Quickplay";
            _subHeader.text = Localize.Key("Menu.Main.Options", subHeaderKey);
            _headerText.text = Localize.Key("Menu.DifficultySelect", "Band.Title");

            int speedPercent = Mathf.RoundToInt(_songSpeed * 100f);
            _speedInput.text = $"{speedPercent}%";

            _songTitleText.text = song.Name;
            _artistText.text = song.Artist;
            _loadingPhrase.text = RichTextUtils.StripRichTextTags(song.LoadingPhrase, RichTextTags.BadTags | RichTextTags.Subscript | RichTextTags.Superscript);

            _sourceIcon.sprite = SongSources.SourceToIcon(song.Source);
            bool hasSourceIcon = _sourceIcon.sprite != null;
            _sourceIcon.gameObject.SetActive(hasSourceIcon);

            var songs = Setlist.IsPlaying
                ? Setlist.ResolveSongs()
                : new List<SongEntry> { song };
            bool isCareer = state.CurrentCareer is not null;
            MenuManager.Instance.Overshell.OpenSong(
                new SongChoice(songs, song, isCareer),
                ringTemplate: _difficultyRing,
                startSong: LoadGameplay,
                exitMenu: MenuManager.Instance.PopMenu);
        }

        private void OnDisable()
        {
            MenuManager.Instance.Overshell.CloseStrip();
        }

        private void LoadGameplay()
        {
            string typed = _speedInput.text.TrimEnd('%');
            float percent = float.Parse(typed);
            float clampedPercent = Mathf.Clamp(percent, MIN_SPEED_PERCENT, MAX_SPEED_PERCENT);

            _songSpeed = clampedPercent / 100f;
            GlobalVariables.State.SongSpeed = _songSpeed;

            GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
        }

        public void SongSpeedEndEdit(string text)
        {
            string typed = text.TrimEnd('%');
            bool parsed = float.TryParse(typed, NumberStyles.Number, null, out float typedPercent);
            float percent = parsed ? typedPercent : DEFAULT_SPEED_PERCENT;
            float clampedPercent = Mathf.Clamp(percent, MIN_SPEED_PERCENT, MAX_SPEED_PERCENT);
            int wholePercent = (int) clampedPercent;

            _speedInput.SetTextWithoutNotify($"{wholePercent}%");
        }
    }
}
