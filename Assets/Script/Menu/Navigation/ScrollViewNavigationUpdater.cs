using UnityEngine;
using UnityEngine.UI;
using YARG.Helpers.Extensions;

namespace YARG.Menu.Navigation
{
    [RequireComponent(typeof(NavigationGroup), typeof(ScrollRect))]
    public class ScrollViewNavigationUpdater : MonoBehaviour
    {
        [SerializeField]
        private RectTransform _contentTransform;

        private NavigationGroup _navigationGroup;
        private ScrollRect _scrollRect;

        private void Awake()
        {
            _navigationGroup = GetComponent<NavigationGroup>();
            _scrollRect = GetComponent<ScrollRect>();
            _contentTransform ??= _scrollRect.content;

            _navigationGroup.SelectionChanged += OnSelectionChanged;
        }

        private void OnSelectionChanged(NavigatableBehaviour selected, SelectionOrigin selectionOrigin)
        {
            // Only scroll it automatically if it's a navigation selection type
            if (selectionOrigin != SelectionOrigin.Navigation || selected == null)
                return;

            ScrollToSelection(
                scrollRect: _scrollRect,
                content: _contentTransform,
                selected: selected);
        }

        public static void ScrollToSelection(NavigatableBehaviour selected)
        {
            var scrollRect = selected.GetComponentInParent<ScrollRect>();
            if (scrollRect == null)
                return;

            ScrollToSelection(
                scrollRect: scrollRect,
                content: scrollRect.content,
                selected: selected);
        }

        private static void ScrollToSelection(ScrollRect scrollRect, RectTransform content, NavigatableBehaviour selected)
        {
            if (!scrollRect.vertical || content == null || selected.transform is not RectTransform item)
                return;

            if (!item.IsChildOf(content))
                return;

            Canvas.ForceUpdateCanvases();

            var viewport = scrollRect.viewport != null ? scrollRect.viewport : (RectTransform) scrollRect.transform;
            var rect = viewport.rect;
            float scrollableHeight = content.rect.height - rect.height;
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, item);
            float bottomFromTop = content.anchoredPosition.y + rect.yMax - bounds.min.y;
            bool firstRowFits = selected.NavigationGroup?.SelectedIndex == 0 && bottomFromTop <= rect.height;
            if (scrollableHeight <= 0f || firstRowFits)
            {
                scrollRect.StopMovement();
                scrollRect.verticalNormalizedPosition = 1f;
                return;
            }

            var heading = FindHeading(item, content);
            if (heading != null)
            {
                var combined = bounds;
                combined.Encapsulate(RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, heading));
                if (combined.size.y <= rect.height)
                    bounds = combined;
            }

            float position = content.anchoredPosition.y;
            if (bounds.max.y > rect.yMax)
                position -= bounds.max.y - rect.yMax;
            else if (bounds.min.y < rect.yMin)
                position += rect.yMin - bounds.min.y;
            else
                return;

            scrollRect.StopMovement();
            position = Mathf.Clamp(position, 0f, scrollableHeight);
            content.anchoredPosition = content.anchoredPosition.WithY(position);
        }

        private static RectTransform FindHeading(RectTransform item, RectTransform content)
        {
            Transform row = item;
            while (row != content && row.parent != content && !row.parent.TryGetComponent<VerticalLayoutGroup>(out _))
            {
                row = row.parent;
            }

            if (row == content)
                return null;

            for (int i = row.GetSiblingIndex() - 1; i >= 0; i--)
            {
                var previous = row.parent.GetChild(i);
                if (!previous.gameObject.activeSelf)
                    continue;

                if (previous.TryGetComponent<NavigatableBehaviour>(out _))
                    return null;

                if (row != item && previous.GetComponentInChildren<NavigatableBehaviour>() != null)
                    return null;

                return previous as RectTransform;
            }

            return null;
        }

        private void OnDestroy()
        {
            _navigationGroup.SelectionChanged -= OnSelectionChanged;
        }
    }
}
