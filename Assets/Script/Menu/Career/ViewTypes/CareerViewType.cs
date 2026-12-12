using UnityEngine;
using YARG.Career;
using YARG.Menu.Persistent;
using YARG.Song;

namespace YARG.Menu.Career
{
    public class CareerViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;

        private readonly TourPreset _tour;
        public TourPreset Tour => _tour;

        public CareerViewType(TourPreset tour)
        {
            _tour = tour;
        }

        public override string GetPrimaryText(bool selected)
        {
            return FormatAs(_tour.Name, TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            return FormatAs(_tour.Description ?? "", TextType.Secondary, selected);
        }

        #nullable enable
        public override Sprite? GetIcon()
        #nullable restore
        {
            var source = string.IsNullOrEmpty(_tour.Source) ? "unknown" : _tour.Source;
            return SongSources.SourceToIcon(source);
        }

        public override void ViewClick()
        {
            CareerListMenu.ReturningFromCareer = true;
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.Career, false);
            if (menu.TryGetComponent<CareerMenu>(out var careerMenu))
            {
                // The save and its progress are resolved once, here, and handed over for the menu to
                // cache. Browsing the list afterwards never reads the database again.
                careerMenu.Initialize(_tour, CareerMenu.LoadProgress(_tour));
                menu.gameObject.SetActive(true);
            }
            else
            {
                ToastManager.ToastError("Failed to initialize career.");
            }
        }
    }
}
