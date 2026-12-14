using YARG.Core;
using YARG.Core.Game;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.ProfileList;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the Adjustments screen and the Modifiers, Accessibility and Open Lane screens it leads to.
    /// </summary>
    internal sealed class AdjustmentScreens
    {
        private readonly OvershellSession _session;
        private readonly CardModel _model;
        private readonly CardRowFactory _rowFactory;
        private readonly CardScreenRows _rows;

        public AdjustmentScreens(OvershellSession session, CardModel model, CardRowFactory rowFactory,
            CardScreenRows rows)
        {
            _session = session;
            _model = model;
            _rowFactory = rowFactory;
            _rows = rows;
        }

        public void BuildAdjustments()
        {
            var profile = _model.Player.Profile;
            string modifierSummary = PlayerSelectionRules.BuildModifierSummary(
                profile, _model.Modifiers, _model.ExcusableModifiers);
            _rows.AddScreenRow(
                header: Localize.Key("Menu.DifficultySelect.Modifiers"),
                body: RowBody.Plain(modifierSummary),
                screen: CardScreen.Modifiers);

            if (PlayerSelectionRules.HasCardAccessibilityOptions(profile, _model.Modifiers))
            {
                _rows.AddScreenRow(
                    header: Localize.Key("Menu.DifficultySelect.Accessibility"),
                    body: RowBody.Plain(PlayerSelectionRules.BuildCardAccessibilitySummary(profile, _model.Modifiers)),
                    screen: CardScreen.Accessibility);
            }

            _rows.AddDoneRow();
        }

        public void BuildModifiers()
        {
            var profile = _model.Player.Profile;
            foreach (var modifier in _model.Modifiers)
            {
                if (!PlayerSelectionRules.IsAccessibilityModifier(modifier))
                {
                    AddModifierToggle(profile, modifier);
                }
            }

            if (profile.GameMode == GameMode.ProKeys)
            {
                _rows.AddScreenRow(
                    header: Localize.Key("Menu.DifficultySelect.DedicatedOpenLane"),
                    body: RowBody.Plain(profile.OpenLaneDisplayType.ToLocalizedName()),
                    screen: CardScreen.OpenLane);
            }

            _rows.AddDoneRow();
        }

        public void BuildAccessibility()
        {
            var profile = _model.Player.Profile;
            if (PlayerSelectionRules.SupportsRangeShifts(profile.GameMode))
            {
                _rowFactory.AddToggle(
                    key: new RowKey(RowId.Toggle, Modifier.RangeCompress),
                    label: Localize.Key("Menu.DifficultySelect.NoRangeShifts"),
                    isOn: () => PlayerSelectionRules.HasNoRangeShifts(profile, _model.Modifiers),
                    toggled: on => _session.EditProfile(_model,
                        target => PlayerSelectionRules.SetNoRangeShifts(target, _model.Modifiers, on)));
            }

            foreach (var modifier in _model.Modifiers)
            {
                if (IsGenericAccessibilityModifier(modifier))
                {
                    AddModifierToggle(profile, modifier);
                }
            }

            _rows.AddDoneRow();
        }

        private static bool IsGenericAccessibilityModifier(Modifier modifier) =>
            PlayerSelectionRules.IsAccessibilityModifier(modifier) && modifier != Modifier.RangeCompress;

        private void AddModifierToggle(YargProfile profile, Modifier modifier)
        {
            _rowFactory.AddToggle(
                key: new RowKey(RowId.Toggle, modifier),
                label: modifier.ToLocalizedName(),
                isOn: () => profile.IsModifierActive(modifier),
                toggled: on => _session.EditProfile(_model, target => SetModifier(target, modifier, on)));
        }

        private static void SetModifier(YargProfile profile, Modifier modifier, bool on)
        {
            if (on)
            {
                profile.AddSingleModifier(modifier);
            }
            else
            {
                profile.RemoveModifiers(modifier);
            }
        }

        public void BuildOpenLane()
        {
            var profile = _model.Player.Profile;
            foreach (var displayType in ProfileSettingsCatalog.OPEN_LANE_DISPLAY_TYPES)
            {
                _rows.AddOptionRow(
                    option: displayType,
                    label: displayType.ToLocalizedName(),
                    isCurrent: displayType == profile.OpenLaneDisplayType,
                    pick: () => _session.EditProfile(_model, target => target.OpenLaneDisplayType = displayType));
            }
        }
    }
}
