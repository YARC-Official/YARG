using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.DifficultySelect
{
    public class RowOrStack : LayoutGroup
    {
        [SerializeField]
        private float _rowSpacing;
        [SerializeField]
        private float _stackSpacing;

        private bool FitsInRow => preferredWidth <= rectTransform.rect.width;

        public override void CalculateLayoutInputHorizontal()
        {
            base.CalculateLayoutInputHorizontal();

            float width = _rowSpacing * (rectChildren.Count - 1);
            foreach (var child in rectChildren)
            {
                width += LayoutUtility.GetPreferredWidth(child);
            }

            SetLayoutInputForAxis(
                totalMin: 0f,
                totalPreferred: width,
                totalFlexible: -1f,
                axis: 0);
        }

        public override void CalculateLayoutInputVertical()
        {
            float rowHeight = 0f;
            float stackHeight = _stackSpacing * (rectChildren.Count - 1);
            foreach (var child in rectChildren)
            {
                float height = LayoutUtility.GetPreferredHeight(child);
                rowHeight = Mathf.Max(rowHeight, height);
                stackHeight += height;
            }

            float neededHeight = FitsInRow ? rowHeight : stackHeight;
            SetLayoutInputForAxis(
                totalMin: neededHeight,
                totalPreferred: neededHeight,
                totalFlexible: -1f,
                axis: 1);
        }

        public override void SetLayoutHorizontal()
        {
            float availableWidth = rectTransform.rect.width;
            float x = 0f;
            foreach (var child in rectChildren)
            {
                float width = Mathf.Min(LayoutUtility.GetPreferredWidth(child), availableWidth);
                SetChildAlongAxis(child, axis: 0, x, width);
                if (FitsInRow)
                {
                    x += width + _rowSpacing;
                }
            }
        }

        public override void SetLayoutVertical()
        {
            float y = 0f;
            foreach (var child in rectChildren)
            {
                float height = LayoutUtility.GetPreferredHeight(child);
                if (FitsInRow)
                {
                    float centeredY = (rectTransform.rect.height - height) / 2f;
                    SetChildAlongAxis(child, axis: 1, centeredY, height);
                }
                else
                {
                    SetChildAlongAxis(child, axis: 1, y, height);
                    y += height + _stackSpacing;
                }
            }
        }
    }
}
