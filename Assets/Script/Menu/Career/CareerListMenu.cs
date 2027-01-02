using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using YARG.Career;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Scores;
using YARG.Settings.Customization;

namespace YARG.Menu.Career
{
    public class CareerListMenu : ListMenu<ViewType, CareerView>
    {
        [SerializeField]
        private TextMeshProUGUI _careerNameText;

        [SerializeField]
        private TextMeshProUGUI _careerDescriptionText;

        [SerializeField]
        private Sprite[] _fanSprites;

        private CareerBandPanel _bandPanel;

        protected override int ExtraListViewPadding => 10;
        private CareerBand SelectedBand => CareerBands.Active ?? (CurrentSelection as BandViewType)?.Band;

        // TEMPORARY (Phase D): only used by the auto-open shortcut below.
        private bool _autoOpenChecked;

        protected override void OnEnable()
        {
            base.OnEnable();

            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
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
                new NavigationScheme.Entry(MenuAction.Yellow, "Menu.Career.Band.Rename", RenameBand),
                new NavigationScheme.Entry(MenuAction.Blue, "Menu.Career.Band.Delete", DeleteBand),
                new NavigationScheme.Entry(MenuAction.Orange, "Menu.Career.Band.EditMembers", EditMembers),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back",
                    Back, hide: true),
            }, false));

            Refresh();
        }

        protected override void OnDisable()
        {
            base.OnDisable();

            Navigator.Instance.PopScheme();
        }

        protected override List<ViewType> CreateViewList()
        {
            var viewList = new List<ViewType>();

            if (CustomContentManager.Careers == null)
            {
                return viewList;
            }

            if (CareerBands.Active is null)
            {
                viewList.AddRange(ScoreContainer.Careers.GetBands()
                    .Select(band => new BandViewType(band, () => SelectBand(band))));
                viewList.Add(new BandViewType(null, CreateBand));
                return viewList;
            }

            foreach (var career in CustomContentManager.Careers.DefaultPresets)
            {
                viewList.Add(new CareerViewType(career));
            }

            foreach (var career in CustomContentManager.Careers.CustomPresets)
            {
                viewList.Add(new CareerViewType(career));
            }

            viewList.Add(new ButtonViewType(Localize.Key("Menu.Career.CreateTour.Row"), CreateTour));
            return viewList;
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();
            _careerNameText.text = CurrentSelection?.GetPrimaryText(true);
            _careerDescriptionText.text = CurrentSelection?.GetSecondaryText(true);
            _bandPanel ??= CareerBandPanel.Create(_careerNameText, _careerDescriptionText, _fanSprites);
            _bandPanel.ShowBandOrHidePanel(SelectedBand);
        }

        private void Refresh()
        {
            if (CareerBands.Active is not null && !CareerBands.HasMemberPlaying(CareerBands.Active))
            {
                SetBand(null);
            }

            RequestViewListUpdate();
            OnSelectedIndexChanged();
        }

        private void SetBand(CareerBand band)
        {
            CareerBands.Active = band;
            RequestViewListUpdate();
            SelectedIndex = 0;
        }

        private void SelectBand(CareerBand band)
        {
            if (!CareerBands.HasMemberPlaying(band))
            {
                ToastManager.ToastWarning(Localize.Key("Menu.Career.Band.NeedMemberToast"));
                return;
            }

            SetBand(band);
        }

        private void CreateBand()
        {
            var playing = PlayerContainer.Players.Where(player => !player.SittingOut && !player.Profile.IsBot)
                .Select(player => player.Profile.Id);

            DialogManager.Instance.ShowRenameDialog(Localize.Key("Menu.Career.Band.AskName"), name =>
                PickMembers(name, playing, members =>
                {
                    var band = ScoreContainer.Careers.CreateBand(name, members);
                    SetBand(CareerBands.HasMemberPlaying(band) ? band : null);
                }).Forget());
        }

        private static void CreateTour()
        {
            DialogManager.Instance.ShowRenameDialog(Localize.Key("Menu.Career.CreateTour.NameTitle"), name =>
                OpenTour(CareerCustomTours.Create(name)).Forget());
        }

        private static async UniTaskVoid OpenTour(CareerPreset tour)
        {
            await DialogManager.Instance.WaitUntilCurrentClosed();
            CustomContentManager.Careers.AddPreset(tour);
            new CareerViewType(tour).ViewClick();
        }

        private void EditMembers()
        {
            if (SelectedBand is not { } band)
            {
                return;
            }

            PickMembers(band.Name, ScoreContainer.Careers.GetBandMembers(band.Id), members =>
            {
                ScoreContainer.Careers.SetBandMembers(band.Id, members);
                Refresh();
            }).Forget();
        }

        private static async UniTaskVoid PickMembers(string bandName, IEnumerable<Guid> current,
            Action<List<Guid>> onConfirm)
        {
            await DialogManager.Instance.WaitUntilCurrentClosed();

            var profiles = PlayerContainer.Profiles.Where(profile => !profile.IsBot).ToList();
            var members = profiles.Select(profile => profile.Id).Intersect(current).ToHashSet();

            var dialog = DialogManager.Instance.ShowList(Localize.KeyFormat("Menu.Career.Band.PickMembers", bandName));
            var navGroup = dialog.GetComponentInChildren<NavigationGroup>();
            dialog.ClearButtons();
            foreach (var profile in profiles)
            {
                ColoredButton button = null;
                button = dialog.AddListButton(profile.Name, () =>
                {
                    if (!members.Remove(profile.Id))
                    {
                        members.Add(profile.Id);
                    }

                    ShowMember(button, members.Contains(profile.Id));
                }, false);
                ShowMember(button, members.Contains(profile.Id));
                navGroup.AddNavigatable(
                    RuntimeNavigatable.AttachTextHighlight(button.gameObject, button.OnClick.Invoke));
            }

            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton,
                DialogManager.Instance.ClearDialog);
            dialog.AddDialogButton("Menu.Common.Confirm", MenuData.Colors.ConfirmButton, () =>
            {
                if (members.Count == 0)
                {
                    ToastManager.ToastWarning(Localize.Key("Menu.Career.Band.NeedMember"));
                    return;
                }

                DialogManager.Instance.ClearDialog();
                onConfirm(profiles.Select(profile => profile.Id).Where(members.Contains).ToList());
            });
        }

        internal static void ShowMember(ColoredButton button, bool member)
        {
            button.SetBackgroundAndTextColor(member ? MenuData.Colors.NavigationBlue : MenuData.Colors.DarkButton,
                button.Text.color, button.Text.color);
        }

        private void RenameBand()
        {
            if (SelectedBand is not { } band)
            {
                return;
            }

            DialogManager.Instance.ShowRenameDialog(band.Name, name =>
            {
                ScoreContainer.Careers.RenameBand(band.Id, name);
                band.Name = name;
                OnSelectedIndexChanged();
            });
        }

        private void DeleteBand()
        {
            if (SelectedBand is not { } band)
            {
                return;
            }

            DialogManager.Instance.ShowConfirmDeleteDialog(Localize.Key("Menu.Career.Band.DeleteMessage"), () =>
            {
                ScoreContainer.Careers.SoftDeleteBand(band.Id);
                SetBand(null);
            }, band.Name);
        }

        public void Back()
        {
            if (CareerBands.Active is not null)
            {
                SetBand(null);
                return;
            }

            MenuManager.Instance.PopMenu();
        }
    }
}
