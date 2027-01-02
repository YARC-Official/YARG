using System;
using System.Collections.Generic;
using System.Drawing.Text;
using UnityEngine;
using YARG.Assets.Script.Gameplay.Player;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Keys;
using YARG.Gameplay.Player;
using YARG.Helpers.Extensions;
using YARG.Themes;

namespace YARG.Gameplay.Visuals
{
    public sealed class FiveLaneKeysNoteElement : NoteElement<GuitarNote, FiveLaneKeysPlayer>
    {
        private const float OPEN_LANE_SCALE_FACTOR = 5f / 6f;
        private Vector3 OPEN_LANE_SCALE = new(OPEN_LANE_SCALE_FACTOR, OPEN_LANE_SCALE_FACTOR, 1);

        private enum NoteType
        {
            Normal = 0,
            Open = 1,
            Wildcard = 2,
            Count
        }

        [Space]
        [SerializeField]
        private SustainLine _normalSustainLine;
        [SerializeField]
        private SustainLine _openSustainLine;
        [SerializeField]
        private SustainLine _wildcardSustainLine;

        private SustainLine _sustainLine;

        // Make sure the remove it later if it has a sustain
        protected override float RemovePointOffset => (float) NoteRef.TimeLength * Player.NoteSpeed;

        public override void SetThemeModels(
            Dictionary<ThemeNoteType, GameObject> models,
            Dictionary<ThemeNoteType, GameObject> starPowerModels)
        {
            CreateNoteGroupArrays((int) NoteType.Count);

            AssignNoteGroup(models, starPowerModels, (int) NoteType.Normal, ThemeNoteType.Normal);
            AssignNoteGroup(models, starPowerModels, (int) NoteType.Open,     ThemeNoteType.Open);
            AssignNoteGroup(models, starPowerModels, (int) NoteType.Wildcard, ThemeNoteType.Wildcard);
        }

        protected override void InitializeElement()
        {
            base.InitializeElement();

            var noteGroups = IsStarPowerVisible ? StarPowerNoteGroups : NoteGroups;

            if (Player.IsNormalNote(NoteRef))
            {
                // Deal with non-open notes
                var lane = Player.GetLanePosition((FiveFretGuitarFret) NoteRef.Fret);

                // Set the position
                transform.localPosition = new Vector3(GetElementX(lane, Player.LaneCount), 0f, 0f);

                // Set the scale; in more complex scenarios this can be computed as 5f/Player.LaneCount, but since we only have two
                // possible lane counts, it's more efficient to just precompute the one nondefault scale
                if (Player.UsingOpenLane) {
                    gameObject.transform.localScale = OPEN_LANE_SCALE;
                }

                // Get which note model to use
                NoteGroup = NoteRef.Type switch
                {
                    GuitarNoteType.Strum or
                    GuitarNoteType.Hopo  or
                    GuitarNoteType.Tap   => noteGroups[(int) NoteType.Normal],
                    _ => throw new ArgumentOutOfRangeException(nameof(NoteRef.Type))
                };

                _sustainLine = _normalSustainLine;
            }
            else if (NoteRef.FiveLaneKeysAction is FiveLaneKeysEngine.FiveLaneKeysAction.OpenNote)
            {
                // Deal with open notes

                // Set the position
                transform.localPosition = Vector3.zero;

                // Get which note model to use
                NoteGroup = NoteRef.Type switch
                {
                    GuitarNoteType.Strum or
                    GuitarNoteType.Hopo or
                    GuitarNoteType.Tap   => noteGroups[(int) NoteType.Open],
                    _ => throw new ArgumentOutOfRangeException(nameof(NoteRef.Type))
                };

                _sustainLine = _openSustainLine;
            }
            else
            {
                // Deal with wildcard notes
                transform.localPosition = Vector3.zero;

                NoteGroup = noteGroups[(int) NoteType.Wildcard];

                _sustainLine = _wildcardSustainLine;
            }

            // Show and set material properties
            NoteGroup.SetActive(true);
            NoteGroup.Initialize();

            // Set line length
            if (NoteRef.IsSustain)
            {
                _sustainLine.gameObject.SetActive(true);

                float len = (float) NoteRef.TimeLength * Player.NoteSpeed;
                _sustainLine.Initialize(len);
            }

            // Set note and sustain color
            UpdateColor();
        }

        public override void HitNote()
        {
            base.HitNote();

            if (NoteRef.IsSustain)
            {
                HideNotes();
            }
            else
            {
                ParentPool.Return(this);
            }
        }


        public override void MissNote()
        {
            base.MissNote();

            UpdateColor();
        }

        protected override void UpdateElement()
        {
            base.UpdateElement();

            UpdateSustain();
        }

        protected override void OnNoteStateChanged()
        {
            base.OnNoteStateChanged();

            UpdateColor();
        }

        public override void OnStarPowerUpdated()
        {
            base.OnStarPowerUpdated();

            UpdateColor();
        }

        protected override bool CalcStarPowerVisible()
        {
            if (!Player.BaseParameters.StarPowerEnabled || !NoteRef.IsStarPower)
            {
                return false;
            }
            return !(((KeysEngineParameters) Player.BaseParameters).NoStarPowerOverlap && Player.BaseStats.IsStarPowerActive);
        }

        private void UpdateSustain()
        {
            _sustainLine.UpdateSustainLine();
        }

        private void UpdateColor()
        {
            var colors = Player.Player.ColorProfile.FiveFretGuitar;

            // Get which note color to use
            var colorNoStarPower = colors.GetNoteColor(NoteRef.Fret);
            var color = IsStarPowerVisible
                ? colors.GetNoteStarPowerColor(NoteRef.Fret)
                : colorNoStarPower;

            if (NoteRef.WasMissed)
            {
                color = colors.Miss;
            }

            // Set the note color if not hidden
            if (!NoteRef.WasHit)
            {
                NoteGroup.SetColorWithEmission(color.ToUnityColor(), colorNoStarPower.ToUnityColor());

                // Set the metal color
                NoteGroup.SetMetalColor(colors.GetMetalColor(IsStarPowerVisible).ToUnityColor());
            }

            // The rest of this method is for sustain only
            if (!NoteRef.IsSustain) return;

            _sustainLine.SetState(SustainState, color.ToUnityColor());
        }

        protected override void HideElement()
        {
            HideNotes();

            _normalSustainLine.gameObject.SetActive(false);
            _openSustainLine.gameObject.SetActive(false);
            _wildcardSustainLine.gameObject.SetActive(false);
        }
    }
}