using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using YARG.Assets.Script.Helpers;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileList;
using YARG.Player;
using YARG.Settings.Customization;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the Adjustments screen and the Modifiers, Accessibility and Open Lane screens it leads to.
    /// </summary>
    internal sealed class AdjustmentScreens
    {
        private readonly OvershellSession _session;
        private readonly CardModel _model;
        private readonly CardView _view;
        private readonly CardScreenRows _rows;

        public AdjustmentScreens(OvershellSession session, CardModel model, CardView view, CardScreenRows rows)
        {
            _session = session;
            _model = model;
            _view = view;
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
                _view.AddToggle(
                    key: new RowKey(RowId.Toggle, Modifier.RangeCompress),
                    label: Localize.Key("Menu.DifficultySelect.NoRangeShifts"),
                    isOn: () => PlayerSelectionRules.HasNoRangeShifts(profile, _model.Modifiers),
                    toggled: on => _session.EditProfile(_model,
                        target => PlayerSelectionRules.SetNoRangeShifts(target, _model.Modifiers, on)));
            }

            foreach (var modifier in _model.Modifiers)
            {
                if (PlayerSelectionRules.IsAccessibilityModifier(modifier) && modifier != Modifier.RangeCompress)
                {
                    AddModifierToggle(profile, modifier);
                }
            }

            _rows.AddDoneRow();
        }

        private void AddModifierToggle(YargProfile profile, Modifier modifier)
        {
            _view.AddToggle(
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
