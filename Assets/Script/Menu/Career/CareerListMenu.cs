using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Career;
using YARG.Core.Input;
using YARG.Localization;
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
        private CareerBand TargetBand => CareerBands.Active ?? (CurrentSelection as BandViewType)?.Band;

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
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back",
                    Back, hide: true),
            }, false));

            if (CareerBands.Active is not null && !HasMemberPlaying(CareerBands.Active))
            {
                SetBand(null);
            }

            RequestViewListUpdate();
            OnSelectedIndexChanged();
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

            return viewList;
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();
            _careerNameText.text = CurrentSelection?.GetPrimaryText(true);
            _careerDescriptionText.text = CurrentSelection?.GetSecondaryText(true);
            _bandPanel ??= CareerBandPanel.Create(_careerNameText, _careerDescriptionText, _fanSprites);
            _bandPanel.Show(TargetBand);
        }

        private void SetBand(CareerBand band)
        {
            CareerBands.Active = band;
            RequestViewListUpdate();
            SelectedIndex = 0;
        }

        private static bool HasMemberPlaying(CareerBand band)
        {
            var members = ScoreContainer.Careers.GetBandMembers(band.Id);
            return PlayerContainer.Players.Any(player =>
                !player.SittingOut && !player.Profile.IsBot && members.Contains(player.Profile.Id));
        }

        private void SelectBand(CareerBand band)
        {
            if (!HasMemberPlaying(band))
            {
                ToastManager.ToastWarning(Localize.Key("Menu.Career.Band.NeedMemberToast"));
                return;
            }

            SetBand(band);
        }

        private void CreateBand()
        {
            var members = PlayerContainer.Players.Where(player => !player.SittingOut && !player.Profile.IsBot)
                .Select(player => player.Profile.Id)
                .ToList();
            if (members.Count == 0)
            {
                ToastManager.ToastWarning(Localize.Key("Menu.Career.Band.NeedMemberToast"));
                return;
            }

            DialogManager.Instance.ShowRenameDialog(Localize.Key("Menu.Career.Band.AskName"),
                name => SetBand(ScoreContainer.Careers.CreateBand(name, members)));
        }

        private void RenameBand()
        {
            if (TargetBand is not { } band)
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
            if (TargetBand is not { } band)
            {
                return;
            }

            DialogManager.Instance.ShowConfirmDeleteDialog(Localize.Key("Menu.Career.Band.DeleteMessage"), () =>
            {
                ScoreContainer.Careers.SoftDeleteBand(band.Id);
                SetBand(null);
            }, band.Name);
        }

        private void Back()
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
