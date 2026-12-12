using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Audio;
using YARG.Career;
using YARG.Core.Audio;
using YARG.Core.Song;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Scores;
using YARG.Settings;
using YARG.Settings.Customization;

namespace YARG.Menu.Career
{
    /// <summary>
    /// The way into careers, in two steps on one list: pick the band, then the career. Only a band with a
    /// member connected (players join through the overshell) can be picked.
    /// </summary>
    public class CareerListMenu : ListMenu<ViewType, CareerView>
    {
        public enum Step
        {
            Bands,
            Careers,
        }

        [SerializeField]
        private TextMeshProUGUI _careerNameText;

        [SerializeField]
        private TextMeshProUGUI _careerDescriptionText;

        // The band's home screen (see CareerBandHome).
        [SerializeField]
        private Sprite _bandFallbackSprite;
        [SerializeField]
        private Sprite _starSprite;
        [SerializeField]
        private Sprite _goldStarSprite;
        [SerializeField]
        private CareerFanArt _fanArt;

        protected override int ExtraListViewPadding => 10;

        // Kept for the session: coming back from a career returns to the career list, not the bands.
        private static Step _step = Step.Bands;

        /// <summary>
        /// Set when a career is opened from this list, so that coming back lands on the careers again.
        /// Any other way in starts at the bands.
        /// </summary>
        public static bool ReturningFromCareer { get; set; }

        public Step CurrentStep => _step;

        private bool _schemePushed;
        private bool _createPrompted;

        private bool _backButtonWired;

        /// <summary>
        /// The header's back arrow closes the menu outright (MenuObject.CloseMenu); here it steps back
        /// from the careers to the bands like the Back button does.
        /// </summary>
        private void WireHeaderBackButton()
        {
            if (_backButtonWired)
            {
                return;
            }

            _backButtonWired = true;
            foreach (var button in GetComponentsInChildren<UnityEngine.UI.Button>(true))
            {
                var onClick = button.onClick;
                for (var i = 0; i < onClick.GetPersistentEventCount(); i++)
                {
                    if (onClick.GetPersistentMethodName(i) != nameof(MenuObject.CloseMenu))
                    {
                        continue;
                    }

                    onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
                    onClick.AddListener(Back);
                }
            }
        }

        protected override void OnEnable()
        {
            base.OnEnable();

            WireHeaderBackButton();

            var keepStep = ReturningFromCareer && ActiveBand() is not null;
            ReturningFromCareer = false;
            _step = keepStep ? Step.Careers : Step.Bands;

            SetNavigation();
            Refresh();
            SelectDefaultRow();
            PlayerContainer.PlayerAdded += OnPlayersChanged;
            PlayerContainer.PlayerRemoved += OnPlayersChanged;

            // Nothing to pick from: go straight to making a band.
            if (_step == Step.Bands && !_createPrompted && ScoreContainer.Careers is { } careers &&
                careers.GetBands().Count == 0)
            {
                _createPrompted = true;
                CreateBand();
            }
        }

        protected override void OnDisable()
        {
            base.OnDisable();

            PlayerContainer.PlayerAdded -= OnPlayersChanged;
            PlayerContainer.PlayerRemoved -= OnPlayersChanged;

            if (_schemePushed && Navigator.Instance != null)
            {
                Navigator.Instance.PopScheme();
            }

            _schemePushed = false;
            StopAnthem();
            StemSettings.ApplySettings = true;
        }

        private void SetNavigation()
        {
            if (_schemePushed)
            {
                Navigator.Instance.PopScheme();
            }

            var entries = new List<NavigationScheme.Entry>
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up",
                    ctx => {
                        SetWrapAroundState(!ctx.IsRepeat);
                        SelectedIndex--;
                    }),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down",
                    ctx => {
                        SetWrapAroundState(!ctx.IsRepeat);
                        SelectedIndex++;
                    }),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm",
                    () => CurrentSelection?.ViewClick()),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Back, hide: true),
            };

            if (_step == Step.Bands)
            {
                entries.Add(new NavigationScheme.Entry(MenuAction.Blue, "Menu.Career.Band.Manage", ManageSelectedBand));
            }
            else
            {
                entries.Add(new NavigationScheme.Entry(MenuAction.Orange, "Menu.Career.CreateTour.Row",
                    () => CreateTour().Forget()));
                entries.Add(new NavigationScheme.Entry(MenuAction.Blue, "Menu.Career.Band.Manage", ManageActiveBand));
            }

            _ = Navigator.Instance.PushScheme(new NavigationScheme(entries, false));
            _schemePushed = true;
        }

        private static CareerBand ActiveBand() => CareerBands.ActiveBand(ScoreContainer.Careers);

        private void GoTo(Step step)
        {
            _step = step;
            SetNavigation();
            Refresh();
            SelectDefaultRow();
        }

        /// <summary>
        /// The row a step opens on: the active band, or the first career.
        /// </summary>
        private void SelectDefaultRow()
        {
            var active = CareerBands.ActiveBandId;
            var found = _step == Step.Bands
                ? SetIndexTo(view => view is BandChoiceViewType band && band.Band.Id == active)
                : SetIndexTo(view => view is CareerViewType);

            if (!found)
            {
                SelectedIndex = 0;
            }
        }

        protected override List<ViewType> CreateViewList()
        {
            var viewList = new List<ViewType>();
            var careers = ScoreContainer.Careers;

            if (CustomContentManager.Careers == null || careers is null)
            {
                return viewList;
            }

            // A band that is gone (deleted) sends the careers back to the bands.
            if (_step != Step.Bands && ActiveBand() is null)
            {
                _step = Step.Bands;
            }

            if (_step == Step.Bands)
            {
                AddBandRows(viewList, careers);
            }
            else
            {
                AddCareerRows(viewList);
            }

            return viewList;
        }

        private void AddBandRows(List<ViewType> viewList, CareerDatabase careers)
        {
            var bands = careers.GetBands();
            foreach (var band in bands)
            {
                var members = CareerBands.MemberProfiles(careers, band.Id);
                var connected = members.Count(profile => PlayerContainer.GetPlayerFromProfile(profile) is not null);
                viewList.Add(new BandChoiceViewType(band, connected, members.Count, SelectBand));
            }

            viewList.Add(new CareerActionViewType(Localize.Key("Menu.Career.Band.New"),
                Localize.Key(bands.Count == 0 ? "Menu.Career.Band.NewHintNone" : "Menu.Career.Band.NewHint"),
                CreateBand));
        }

        private void AddCareerRows(List<ViewType> viewList)
        {
            foreach (var tour in CustomContentManager.Careers.DefaultPresets)
            {
                viewList.Add(new CareerViewType(tour));
            }

            foreach (var tour in CustomContentManager.Careers.CustomPresets)
            {
                viewList.Add(new CareerViewType(tour));
            }

            viewList.Add(new CareerActionViewType(Localize.Key("Menu.Career.CreateTour.Row"),
                Localize.Key("Menu.Career.CreateTour.RowDetail"), () => CreateTour().Forget()));
        }

        /// <summary>
        /// A new tour the band builds show by show (see <see cref="CareerCustomTours"/>), named by the
        /// players, then opened.
        /// </summary>
        private async UniTaskVoid CreateTour()
        {
            if (DialogManager.Instance.IsDialogShowing || ActiveBand() is not { } band)
            {
                return;
            }

            var fallback = Localize.KeyFormat("Menu.Career.CreateTour.DefaultName", band.Name);
            var name = await CareerBandDialogs.AskText(Localize.Key("Menu.Career.CreateTour.NameTitle"), fallback);
            if (name is null)
            {
                return;
            }

            var tour = CareerCustomTours.NewTour(string.IsNullOrWhiteSpace(name) ? fallback : name.Trim(),
                Localize.KeyFormat("Menu.Career.CreateTour.Description", band.Name),
                Localize.KeyFormat("Menu.Career.CreateTour.ShowName", 1));
            CustomContentManager.Careers.AddPreset(tour);
            new CareerViewType(tour).ViewClick();
        }

        private static bool MemberConnected(List<Guid> members)
        {
            return PlayerContainer.Players.Any(player => members.Contains(player.Profile.Id));
        }

        private void SelectBand(CareerBand band)
        {
            if (!MemberConnected(ScoreContainer.Careers.GetBandMembers(band.Id)))
            {
                ToastManager.ToastWarning(Localize.Key("Menu.Career.Band.NeedMemberToast"));
                return;
            }

            CareerBands.ActiveBandId = band.Id;
            GoTo(Step.Careers);
        }

        // Players join and leave through the overshell: which bands can be picked changes with them.
        private void OnPlayersChanged(YargPlayer player) => Refresh();

        private void CreateBand()
        {
            if (DialogManager.Instance.IsDialogShowing)
            {
                return;
            }

            // The dialogs make the new band the active one; then it is on to its careers, if one of
            // its members is playing.
            var before = CareerBands.ActiveBandId;
            CareerBandDialogs.CreateBand(() =>
            {
                if (CareerBands.ActiveBandId != before && ActiveBand() is { } band && _step == Step.Bands &&
                    MemberConnected(ScoreContainer.Careers.GetBandMembers(band.Id)))
                {
                    GoTo(Step.Careers);
                }
                else
                {
                    Refresh();
                }
            });
        }

        private void ManageSelectedBand()
        {
            if (CurrentSelection is BandChoiceViewType row)
            {
                CareerBandDialogs.ShowManage(row.Band, Refresh);
            }
        }

        /// <summary>
        /// Manage Band on the careers: the chosen band. Deleting it there sends the list back to the bands.
        /// </summary>
        private void ManageActiveBand()
        {
            if (ActiveBand() is { } band)
            {
                CareerBandDialogs.ShowManage(band, () =>
                {
                    if (ActiveBand() is null)
                    {
                        GoTo(Step.Bands);
                    }
                    else
                    {
                        Refresh();
                    }
                });
            }
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();
            UpdateHeader();
        }

        private void UpdateHeader()
        {
            // The band's home screen stays up through the tours.
            var band = _step != Step.Bands ? ActiveBand() : null;

            _title ??= new CareerHeaderTitle(this);
            if (band is null)
            {
                _title.ShowBandSelection();
            }
            else
            {
                _title.ShowName(band.Name);
            }

            UpdateAnthem(band);

            // On the band picker the panel previews the highlighted band (its music only starts once
            // the band is picked).
            band ??= (CurrentSelection as BandChoiceViewType)?.Band;
            if (band is null)
            {
                ShowBandHome(null);
                _careerNameText.text = CurrentSelection?.GetPrimaryText(true);
                _careerDescriptionText.text = CurrentSelection?.GetSecondaryText(true);
                return;
            }

            ShowBandHome(band);
        }

        private CareerHeaderTitle _title;
        private CareerBandHome _bandHome;
        private GameObject _textColumn;
        private Guid? _sheetBand;
        private CareerBandSheet _sheet;

        /// <summary>
        /// The left panel is the chosen (or highlighted) band's home screen (see <see cref="CareerBandHome"/>),
        /// or else the selected row's name and description.
        /// </summary>
        private void ShowBandHome(CareerBand band)
        {
            if (_textColumn == null)
            {
                var layout = _careerNameText.GetComponentInParent<VerticalLayoutGroup>(true);
                _textColumn = layout != null ? layout.gameObject : _careerNameText.gameObject;
            }

            if (band is null)
            {
                if (_bandHome != null)
                {
                    _bandHome.Hide();
                }

                _textColumn.SetActive(true);
                return;
            }

            if (_bandHome == null)
            {
                // Beside the text column, over the whole panel.
                _bandHome = CareerBandHome.Create((RectTransform) _textColumn.transform.parent, new CareerBandHome.Art
                {
                    Star = _starSprite,
                    GoldStar = _goldStarSprite,
                    Fans = _fanArt,
                    TitleTemplate = _careerNameText,
                    BodyTemplate = _careerDescriptionText,
                });
            }

            // The band's totals across all its careers. Loaded once per band; Refresh drops it when the
            // band may have changed.
            if (_sheet is null || _sheetBand != band.Id)
            {
                _sheet = CareerBandSheet.Load(ScoreContainer.Careers, band.Id, CareerBands.AllTours());
                _sheetBand = band.Id;
            }

            // Who is in the band while choosing one; after that, no band mate connected, if so.
            string notice = null;
            if (_step == Step.Bands)
            {
                var members = CareerBands.MemberNames(ScoreContainer.Careers, band.Id);
                notice = Localize.KeyFormat("Menu.Career.Band.Members", members.Count == 0
                    ? Localize.Key("Menu.Career.Band.NoMembers")
                    : Localize.List(members));
            }
            else if (!MemberConnected(ScoreContainer.Careers.GetBandMembers(band.Id)))
            {
                notice = Localize.Key("Menu.Career.Band.NeedMemberShort");
            }

            var custom = CareerIcons.BandIcon(band.Id);
            _textColumn.SetActive(false);
            _bandHome.Show(band, _sheet, custom != null ? custom : _bandFallbackSprite, custom != null, notice);
        }

        /// <summary>
        /// Rebuilds the list and the header, after the bands or the players changed.
        /// </summary>
        public void Refresh()
        {
            _sheet = null;
            RequestViewListUpdate();
            UpdateHeader();
        }

        private const double ANTHEM_FADE_DURATION = 1.25;

        private readonly PreviewPlayer _anthemPlayer = new();
        private Guid? _anthemBand;

        /// <summary>
        /// One of the band's own songs plays behind its home screen, from the moment the band is
        /// picked until the list is left or goes back to the bands (see <see cref="CareerBandAnthem"/>).
        /// </summary>
        private void UpdateAnthem(CareerBand band)
        {
            if (band?.Id == _anthemBand)
            {
                return;
            }

            StopAnthem();
            if (band is null)
            {
                return;
            }

            _anthemBand = band.Id;

            var volume = SettingsManager.Settings.PreviewVolume.Value;
            var song = volume > 0 ? PickAnthem(band) : null;
            if (song is null)
            {
                return;
            }

            StemSettings.ApplySettings = SettingsManager.Settings.ApplyVolumesInMusicLibrary.Value;
            _ = _anthemPlayer.StartPreview(song, volume, 1f, 0, ANTHEM_FADE_DURATION,
                SettingsManager.Settings.CensorMatureContent.Value);
        }

        /// <summary>
        /// A random song the band has stars on, each as likely as its best stars there.
        /// </summary>
        private static SongEntry PickAnthem(CareerBand band)
        {
            try
            {
                var sheet = CareerBandSheet.Load(ScoreContainer.Careers, band.Id, CareerBands.AllTours());
                var songs = sheet.History
                    .Where(playedShow => playedShow.Song?.SongEntry is not null && playedShow.Stars > 0)
                    .GroupBy(playedShow => playedShow.Song.SongEntry)
                    .Select(group => (song: group.Key, stars: group.Max(playedShow => playedShow.Stars)))
                    .ToList();

                var weights = songs.Select(entry => entry.stars).ToList();
                var total = CareerBandAnthem.Total(weights);
                var index = total > 0 ? CareerBandAnthem.Pick(weights, UnityEngine.Random.Range(0, total)) : -1;
                return index >= 0 ? songs[index].song : null;
            }
            catch (Exception e)
            {
                YARG.Core.Logging.YargLogger.LogException(e, "Career: failed to pick the band's song.");
                return null;
            }
        }

        private void StopAnthem()
        {
            _anthemBand = null;
            _ = _anthemPlayer.StopPreview();
        }

        private void OnDestroy()
        {
            _anthemPlayer.Dispose();
        }

        private void Back()
        {
            switch (_step)
            {
                case Step.Careers:
                    GoTo(Step.Bands);
                    break;
                default:
                    MenuManager.Instance.PopMenu();
                    break;
            }
        }
    }
}
