using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Sizing rules for a card's rows: avatars, wrapped text, dividers and toggle alignment.
    /// Each method reads the rows it is given and applies the result to them.
    /// </summary>
    internal static class CardLayout
    {
        private const float AVATAR_MARGIN = 6f;
        private const float AVATAR_EDGE = 6f;

        public static void FitAvatar(ItemCardRow row, float cardWidth)
        {
            float fullSize = row.BaseHeight - AVATAR_EDGE * 2f;
            float size = Mathf.Min(fullSize, cardWidth * CardPresenter.AVATAR_WIDTH_SHARE);
            float scale = size / fullSize;
            float edge = AVATAR_EDGE * 2f * scale;
            float gap = AVATAR_MARGIN * scale;
            row.Item.FitAvatar(row.BaseHeight, size, edge);

            int horizontalPadding = Mathf.CeilToInt(edge + size + gap);
            row.AvatarLayout.padding = new RectOffset(horizontalPadding, horizontalPadding, 0, 0);
        }

        public static void WrapLongRows(List<CardRow> rows, RectTransform card)
        {
            if (!rows.Exists(row => row is ItemCardRow itemRow && itemRow.WrapIfLong))
            {
                return;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(card);
            foreach (var row in rows)
            {
                if (row is ItemCardRow itemRow && itemRow.WrapIfLong)
                {
                    bool wrapped = itemRow.Item.WrapIfLong();
                    float height = itemRow.BaseHeight + (wrapped ? CardPresenter.WRAPPED_LINE_HEIGHT : 0f);
                    itemRow.Item.GetComponent<LayoutElement>().preferredHeight = height;
                }
            }
        }

        public static void SizeDividers(List<CardRow> rows, float canvasScale)
        {
            float thickness = 1f / canvasScale;
            foreach (var row in rows)
            {
                if (row.Divider != null)
                {
                    row.Divider.offsetMin = new Vector2(0f, -thickness);
                }
            }
        }

        public static void UpdateDividers(List<CardRow> rows, Object selected)
        {
            int selectedIndex = rows.FindIndex(row => row.Navigatable == selected);
            for (int i = 0; i < rows.Count; i++)
            {
                var divider = rows[i].Divider;
                if (divider != null)
                {
                    divider.gameObject.SetActive(i != selectedIndex && i != selectedIndex + 1);
                }
            }
        }

        public static void RefreshToggles(List<CardRow> rows)
        {
            foreach (var row in rows)
            {
                if (row.Control is ToggleControl toggle)
                {
                    toggle.Toggle.Active = toggle.IsOn();
                }
            }
        }

        public static void FitToggleCentering(List<CardRow> rows)
        {
            bool allTogglesFitCenteredOnRow = rows.TrueForAll(row =>
                row.Control is not ToggleControl toggle || toggle.Toggle.FitsCenteredOnRow());
            foreach (var row in rows)
            {
                if (row.Control is ToggleControl toggle)
                {
                    toggle.Toggle.SetCenteredOnRow(allTogglesFitCenteredOnRow);
                }
            }
        }
    }
}
