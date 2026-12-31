using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Song;
using YARG.Core.Utility;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Overshell;
using YARG.Playlists;
using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.DifficultySelect
{
    public class DifficultySelectMenu : MonoBehaviour
    {
        private const float MIN_SPEED_PERCENT = 10f;
        private const float MAX_SPEED_PERCENT = 5000f;
        private const float DEFAULT_SPEED_PERCENT = 100f;
        private const float SPEED_STEP_PERCENT = 5f;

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
        private SongOptionRow _speedRow;
        [SerializeField]
        private SongOptionRow _noFailRow;
        [SerializeField]
        private TextMeshProUGUI _loadingPhrase;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _songTitleText;
        [SerializeField]
        private TextMeshProUGUI _artistText;
        [SerializeField]
        private SongInfoChip _charterChip;
        [SerializeField]
        private SongInfoChip _albumChip;
        [SerializeField]
        private SongInfoChip _genreChip;
        [SerializeField]
        private SongInfoChip _yearChip;
        [SerializeField]
        private SongInfoChip _lengthChip;
        [SerializeField]
        private Image _sourceIcon;
        [SerializeField]
        private RawImage _albumCover;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _headerText;

        private CancellationTokenSource _albumCoverLoad;

        private void Awake()
        {
            _speedRow.Stepped += StepSongSpeed;
            _noFailRow.Stepped += StepNoFail;
        }

        private void OnEnable()
        {
            var state = GlobalVariables.State;
            var song = state.CurrentSong;

            string subHeaderKey = state.IsPractice ? "Practice" : "Quickplay";
            _subHeader.text = Localize.Key("Menu.Main.Options", subHeaderKey);
            _headerText.text = Localize.Key("Menu.DifficultySelect", "Band.Title");

            int speedPercent = Mathf.RoundToInt(_songSpeed * 100f);
            _speedInput.text = $"{speedPercent}%";

            _noFailRow.gameObject.SetActive(!state.IsPractice);
            ShowNoFail();

            _songTitleText.text = song.Name;
            _artistText.text = song.Artist;
            ShowCharter(song);
            ShowSongDetails(song);
            _loadingPhrase.text = RichTextUtils.StripRichTextTags(song.LoadingPhrase, RichTextTags.BadTags | RichTextTags.Subscript | RichTextTags.Superscript);

            _sourceIcon.sprite = SongSources.SourceToIcon(song.Source);
            bool hasSourceIcon = _sourceIcon.sprite != null;
            _sourceIcon.gameObject.SetActive(hasSourceIcon);

            _albumCoverLoad = new CancellationTokenSource();
            _albumCover.LoadAlbumCover(song, _albumCoverLoad.Token);

            var songs = Setlist.IsPlaying
                ? Setlist.ResolveRemainingSongs()
                : new List<SongEntry> { song };
            bool isCareer = state.CurrentCareer is not null;
            var optionRows = state.IsPractice
                ? new[] { _speedRow }
                : new[] { _speedRow, _noFailRow };
            MenuManager.Instance.Overshell.OpenSong(
                new SongChoice(songs, song, isCareer),
                ringTemplate: _difficultyRing,
                startSong: LoadGameplay,
                exitMenu: MenuManager.Instance.PopMenu,
                optionRows: optionRows);
        }

        private void OnDisable()
        {
            MenuManager.Instance.Overshell.CloseStrip();
            ClearAlbumCover();
        }

        private void ClearAlbumCover()
        {
            _albumCoverLoad.Cancel();
            _albumCoverLoad.Dispose();

            Destroy(_albumCover.texture);
            _albumCover.texture = null;
            _albumCover.color = Color.clear;
        }

        private void ShowCharter(SongEntry song)
        {
            string charter = RichTextUtils.StripRichTextTags(song.Charter);
            bool isMissing = string.IsNullOrWhiteSpace(charter) || charter == SongMetadata.DEFAULT_CHARTER;
            string chartedBy = isMissing ? null : Localize.KeyFormat("Menu.DifficultySelect.ChartedBy", charter);
            _charterChip.Show(chartedBy);
        }

        private void ShowSongDetails(SongEntry song)
        {
            var length = TimeSpan.FromMilliseconds(song.SongLengthMilliseconds);
            string lengthFormat = length.Hours > 0 ? @"h\:mm\:ss" : @"m\:ss";
            var textInfo = CultureInfo.CurrentCulture.TextInfo;
            string unknownGenre = Localize.Key("Menu.MusicLibrary.Genre.UnknownGenre");

            _albumChip.Show(song.Album, missingText: SongMetadata.DEFAULT_ALBUM);
            _genreChip.Show(textInfo.ToTitleCase(song.Genre), missingText: textInfo.ToTitleCase(unknownGenre));
            _yearChip.Show(song.ParsedYear, missingText: SongMetadata.DEFAULT_YEAR);
            _lengthChip.Show(length.ToString(lengthFormat));
        }

        private void LoadGameplay()
        {
            _songSpeed = ParseSpeedPercent(_speedInput.text) / 100f;
            GlobalVariables.State.SongSpeed = _songSpeed;

            GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
        }

        private void StepSongSpeed(int direction)
        {
            float percent = ParseSpeedPercent(_speedInput.text) + direction * SPEED_STEP_PERCENT;
            ShowSpeedPercent(Mathf.Clamp(percent, MIN_SPEED_PERCENT, MAX_SPEED_PERCENT));
        }

        private void StepNoFail(int direction)
        {
            var noFail = SettingsManager.Settings.NoFail;
            int modeCount = noFail.PossibleValues.Count;
            int nextIndex = (noFail.CurrentIndex + direction + modeCount) % modeCount;
            noFail.Value = noFail.PossibleValues[nextIndex];
            ShowNoFail();
        }

        private void ShowNoFail()
        {
            string mode = SettingsManager.Settings.NoFail.Value.ToString();
            _noFailRow.ShowValue(Localize.Key("Settings.Setting.NoFail.Dropdown", mode));
        }

        private static float ParseSpeedPercent(string text)
        {
            string typed = text.TrimEnd('%');
            bool parsed = float.TryParse(typed, NumberStyles.Number, null, out float typedPercent);
            float percent = parsed ? typedPercent : DEFAULT_SPEED_PERCENT;
            return Mathf.Clamp(percent, MIN_SPEED_PERCENT, MAX_SPEED_PERCENT);
        }

        public void SongSpeedEndEdit(string text)
        {
            ShowSpeedPercent(ParseSpeedPercent(text));
            MenuManager.Instance.Overshell.CheckSongStart();
        }

        private void ShowSpeedPercent(float percent)
        {
            int wholePercent = (int) percent;
            _speedInput.SetTextWithoutNotify($"{wholePercent}%");
        }
    }
}
