using System;
using YARG.Career;
using YARG.Localization;

namespace YARG.Menu.Career
{
    /// <summary>
    /// A show header row. Unlocked shows report how much of the show's star total has been earned;
    /// the next locked show reports what is still required to reach it and cannot be clicked.
    /// Clicking an unlocked show expands or collapses its songs.
    /// </summary>
    public class TourShowViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Category;

        private readonly TourShow                _show;
        private readonly CareerEvaluation.TourShowResult _result;
        private readonly string                    _lockHint;
        private readonly bool                      _collapsed;
        private readonly Action<TourShow>        _onToggle;

        public TourShowViewType(TourShow show, CareerEvaluation.TourShowResult result, bool collapsed = false,
            Action<TourShow> onToggle = null)
        {
            _show = show;
            _result = result;
            _collapsed = collapsed;
            _onToggle = onToggle;
            IsLocked = _result is null || !_result.Unlocked;
            _lockHint = IsLocked ? BuildLockHint() : null;
        }

        private bool IsLocked { get; }

        public TourShow Show => _show;

        /// <summary>
        /// The career uses fans: the header also shows the fans the show's songs earned.
        /// </summary>
        public bool ShowFans { get; set; }

        /// <summary>
        /// The show's city is the active band's hometown: the header says "Hometown show" (text only).
        /// </summary>
        public bool HometownShow { get; set; }

        /// <summary>How many songs the players pick, in place of the show's user-pick count.</summary>
        public string PicksText { get; set; }

        // A locked show is still selectable so the list can be browsed, but it starts nothing.
        public override bool IsClickable => !IsLocked;

        public override void ViewClick()
        {
            if (!IsLocked)
            {
                _onToggle?.Invoke(_show);
            }
        }

        public override CareerInfo? GetCareerInfo()
        {
            return new CareerInfo
            {
                Kind           = IsLocked ? CareerRowKind.LockedShowHeader : CareerRowKind.ShowHeader,
                Unlocked       = !IsLocked,
                Completed      = _result?.Completed ?? false,
                EarnedStars    = _result?.StarSum ?? 0,
                AvailableStars = _show.Songs?.Length * STARS_PER_SONG ?? 0,
                ShowName       = _show.Name,
                LockHint       = _lockHint,
                // Nothing is listed under a locked or collapsed show, so its header closes the box.
                LastInGroup    = IsLocked || _collapsed || (_show.Songs?.Length ?? 0) == 0,
                Reveal         = 1f,
            };
        }

        public override string GetPrimaryText(bool selected)
        {
            var name = _show.IsBonus ? Localize.KeyFormat("Menu.Career.BonusShow", _show.Name) : _show.Name;
            return FormatAs(name, TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            string text;

            if (IsLocked)
            {
                text = _lockHint;
            }
            else
            {
                text = _show.UnlockType switch
                {
                    UnlockType.StarCount => Localize.KeyFormat("Menu.Career.StarProgress", _result?.StarSum ?? 0, _show.Songs?.Length * STARS_PER_SONG ?? 0),
                    UnlockType.CompletionCount => Localize.KeyFormat("Menu.Career.StarProgress", _result?.CompletedSongs ?? 0, _show.Songs?.Length ?? 0),
                    UnlockType.FanCount => Localize.KeyFormat("Menu.Career.StarProgress", _result?.StarSum ?? 0, _show.Songs?.Length * STARS_PER_SONG ?? 0),
                    _ => "Unknown Unlock Type (how?)"
                };

                if (ShowFans)
                {
                    text = Localize.KeyFormat("Menu.Career.ShowFans", text, (_result?.Fans ?? 0).ToString("N0"));
                }
            }

            // How the show is played (a full set, ...).
            if (CareerSetlistText.ShowLine(_show, PicksText) is { } setlist)
            {
                text = Localize.KeyFormat("Menu.Career.HeaderJoin", text, setlist);
            }

            // The show's contract, which every song of the show is played under unless it has its own.
            if (CareerContractText.Line(_show.Contract, ShowFans) is { } contract)
            {
                text = Localize.KeyFormat("Menu.Career.HeaderJoin", text, contract);
            }

            if (HometownShow)
            {
                text = Localize.KeyFormat("Menu.Career.HeaderJoin", Localize.Key("Menu.Career.Hometown"), text);
            }

            return FormatAs(text, TextType.Secondary, selected);
        }

        /// <summary>
        /// What is still missing for this show.
        /// </summary>
        private string BuildLockHint()
        {
            var remaining = Math.Max(0, _result?.RemainingToUnlock ?? 0);

            return _show.UnlockType switch
            {
                UnlockType.StarCount =>
                    Localize.KeyFormat("Menu.Career.UnlockStars", remaining),
                UnlockType.CompletionCount =>
                    Localize.KeyFormat("Menu.Career.UnlockSongs", remaining),
                UnlockType.FanCount =>
                    Localize.KeyFormat("Menu.Career.UnlockFans", remaining.ToString("N0")),
                _ => Localize.Key("Menu.Career.Locked"),
            };
        }

        public override string ToString()
        {
            return $"TourShowViewType: {_show.Name}{(IsLocked ? " (locked)" : "")}";
        }
    }
}
