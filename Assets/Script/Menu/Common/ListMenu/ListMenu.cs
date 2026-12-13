using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using YARG.Settings;

namespace YARG.Menu.ListMenu
{
    public abstract class ListMenu<TViewType, TViewObject> : MonoBehaviour, IScrollHandler, IListMenuLayoutRefresh
        where TViewType : BaseViewType
        where TViewObject : ViewObject<TViewType>
    {
        private const float SCROLL_TIME = 1f / 60f;

        protected abstract int ExtraListViewPadding { get; }

        [SerializeField]
        private TViewObject _viewObjectPrefab;

        [Space]
        [SerializeField]
        private Transform _viewObjectParent;

        /// <summary>
        /// What the rows are children of. The rect it sits in is the list's viewport.
        /// </summary>
        protected Transform ViewObjectParent => _viewObjectParent;
        [SerializeField]
        private Scrollbar _scrollbar;

        private List<TViewType> _viewList;
        private readonly List<TViewObject> _viewObjects = new();
        private bool _realignBeforeRender;
        private int _effectiveListViewPadding;

        private bool _allowWrapAround;

        public IReadOnlyList<TViewType> ViewList => _viewList;

        private int _selectedIndex;
        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                int previousIndex = _selectedIndex;
                if (_viewList.Count == 0)
                {
                    _selectedIndex = 0;
                }
                else if (_allowWrapAround)
                {
                    // Wrap to bottom/top of list when moving past the start/end range
                    if (value > _viewList.Count - 1)
                    {
                        _selectedIndex = 0;
                    }
                    else if (value < 0)
                    {
                        _selectedIndex = _viewList.Count - 1;
                    }
                    else
                    {
                        _selectedIndex = value;
                    }
                }
                else
                {
                    // Do not allow selection to move past the start or end range
                    _selectedIndex = Mathf.Clamp(value, 0, _viewList.Count - 1);
                }

                int direction = value < previousIndex ? -1 : 1;
                _selectedIndex = FindSelectableIndex(_selectedIndex, direction);

                OnSelectedIndexChanged();
            }
        }

        public TViewType CurrentSelection => _viewList?.Count == 0 ? null : _viewList?[_selectedIndex];

        protected virtual bool CanScroll => true;
        private float _scrollTimer;

        private float _viewObjectHeight;
        private float _parentHeight;

        private int FindSelectableIndex(int startIndex, int direction)
        {
            if (_viewList.Count == 0 || _viewList[startIndex].IsSelectable)
                return startIndex;

            int candidate = startIndex;
            for (int i = 0; i < _viewList.Count; i++)
            {
                candidate += direction;
                if (_allowWrapAround)
                {
                    candidate = (candidate + _viewList.Count) % _viewList.Count;
                }
                else if (candidate < 0 || candidate >= _viewList.Count)
                {
                    break;
                }

                if (_viewList[candidate].IsSelectable)
                    return candidate;
            }

            return startIndex;
        }

        private float       _pendingScroll;
        private InputAction _scrollAction;

        protected virtual void Awake()
        {
            _viewObjectHeight = _viewObjectPrefab.GetComponent<RectTransform>().rect.height;
            _effectiveListViewPadding = ExtraListViewPadding;
            EnsureViewObjectPoolSize();

            RequestViewListUpdate();
        }

        protected virtual void OnEnable()
        {
            _viewObjectHeight = _viewObjectPrefab.GetComponent<RectTransform>().rect.size.y;
            _parentHeight = _viewObjectParent.GetComponent<RectTransform>().rect.size.y;

            UpdateScrollbar();
        }

        protected virtual void OnDisable()
        {
            CancelRealignBeforeRender();
        }

        protected virtual void OnSelectedIndexChanged()
        {
            UpdateScrollbar();
            RefreshViewsObjects();
        }

        /// <summary>
        /// Finds the selectable row approximately one viewport away from the current selection.
        /// Uses the live layout so differently-sized rows are included in the calculation.
        /// </summary>
        protected int GetPageJumpIndex(int direction)
        {
            if (_viewList.Count == 0 || direction == 0 ||
                _viewObjectParent is not RectTransform parentRect ||
                parentRect.parent is not RectTransform viewportRect)
            {
                return SelectedIndex;
            }

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(parentRect);

            var selectedRect = _viewObjects[_effectiveListViewPadding].GetComponent<RectTransform>();
            var selectedBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewportRect, selectedRect);
            float targetY = selectedBounds.center.y - direction * viewportRect.rect.height;

            int bestIndex = SelectedIndex;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < _viewObjects.Count; i++)
            {
                int index = SelectedIndex + i - _effectiveListViewPadding;
                if (index < 0 || index >= _viewList.Count || !_viewList[index].IsSelectable)
                {
                    continue;
                }

                var rect = _viewObjects[i].GetComponent<RectTransform>();
                var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewportRect, rect);
                float distance = Mathf.Abs(bounds.center.y - targetY);
                if (distance < bestDistance)
                {
                    bestIndex = index;
                    bestDistance = distance;
                }
            }

            if ((bestIndex - SelectedIndex) * direction <= 0)
            {
                return SelectedIndex;
            }

            // Leave one selectable row of overlap between pages. Non-selectable rows
            // (such as secondary headers) still contribute to the measured distance,
            // but cannot be the final navigation target.
            int overlapIndex = bestIndex - direction;
            while (overlapIndex >= 0 && overlapIndex < _viewList.Count)
            {
                if (_viewList[overlapIndex].IsSelectable)
                {
                    return overlapIndex;
                }

                overlapIndex -= direction;
            }

            return bestIndex;
        }

        /// <summary>
        /// Sets the <see cref="SelectedIndex"/> to the first match (via the <paramref name="predicate"/>).
        /// If the <paramref name="searchStartIndex"/> is specified, it will offset the select index by that amount.
        /// If nothing is found, the index remains unchanged.
        /// </summary>
        /// <returns>
        /// Whether or not the index was set.
        /// </returns>
        protected bool SetIndexTo(Predicate<TViewType> predicate, int searchStartIndex = 0)
        {
            for (int i = searchStartIndex; i < _viewList.Count; i++)
            {
                if (predicate(_viewList[i]))
                {
                    SelectedIndex = i;
                    return true;
                }
            }

            return false;
        }

        public void OnScrollBarChange()
        {
            SelectedIndex = Mathf.FloorToInt(_scrollbar.value * (_viewList.Count - 1));
        }

        public void SetWrapAroundState(bool newState)
        {
            if (SettingsManager.Settings.WrapAroundNavigation.Value)
            {
                _allowWrapAround = newState;
            }
            else if (_allowWrapAround)
            {
                _allowWrapAround = false;
            }
        }

        private void UpdateScrollbar()
        {
            // Avoid hard crash when loading an empty list
            if (_scrollbar == null) return;

            if (_viewList == null || _viewList.Count == 0)
            {
                _scrollbar.SetValueWithoutNotify(0f);
                return;
            }

            var totalHeight = _viewList.Count * _viewObjectHeight;
            // Make sure handle doesn't become useless when there are multiple songs
            var clampMax = _viewList.Count < 2 ? 1.0f : 0.9f;
            var scrollRatio = Mathf.Clamp(_parentHeight / totalHeight, 0.1f, clampMax);

            _scrollbar.size = scrollRatio;

            _scrollbar.SetValueWithoutNotify((float) SelectedIndex / _viewList.Count);
        }

        protected void RequestViewListUpdate()
        {
            _viewList = CreateViewList();
            if (_viewList.Count > 0)
            {
                _selectedIndex = Mathf.Clamp(_selectedIndex, 0, _viewList.Count - 1);
                if (!_viewList[_selectedIndex].IsSelectable)
                {
                    SelectedIndex = _selectedIndex;
                    return;
                }
            }
            else
            {
                _selectedIndex = 0;
            }
            RefreshViewsObjects();
            UpdateScrollbar();
        }

        protected abstract List<TViewType> CreateViewList();

        public void OnViewportChanged()
        {
            if (!isActiveAndEnabled || _viewObjectParent == null)
            {
                return;
            }

            if (_viewObjectParent.parent is RectTransform viewport)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(viewport);
            }

            _parentHeight = _viewObjectParent.GetComponent<RectTransform>().rect.size.y;

            RefreshViewsObjects();
            UpdateScrollbar();
        }

        public void RefreshViewsObjects()
        {
            EnsureViewObjectPoolSize();
            PopulateViewObjects();

            RealignParentViewObject();

            if (!_realignBeforeRender)
            {
                _realignBeforeRender = true;
                Canvas.willRenderCanvases += RealignParentViewObjectBeforeRender;
            }
        }

        private void PopulateViewObjects()
        {
            for (int i = 0; i < _viewObjects.Count; i++)
            {
                // Hide if it's not in range
                int relativeIndex = i - _effectiveListViewPadding;
                int realIndex = SelectedIndex + relativeIndex;
                if (realIndex < 0 || realIndex >= _viewList.Count)
                {
                    _viewObjects[i].Hide();
                    continue;
                }

                // Otherwise, show
                _viewObjects[i].Show(relativeIndex == 0, _viewList[realIndex]);
            }
        }

        private bool EnsureViewObjectPoolSize()
        {
            int previousPadding = _effectiveListViewPadding;
            if (_viewObjectParent is RectTransform parentRect &&
                parentRect.parent is RectTransform viewportRect && _viewObjectHeight > 0f)
            {
                // At either end of a list, only one side of the pool contains valid rows.
                // Keep enough rows on each side to fill the whole viewport, rather than
                // assuming the configured padding will always exceed the screen height.
                int viewportRows = Mathf.CeilToInt(viewportRect.rect.height / _viewObjectHeight) + 1;
                _effectiveListViewPadding = Mathf.Max(_effectiveListViewPadding, viewportRows);
            }

            int requiredCount = _effectiveListViewPadding * 2 + 1;
            bool poolChanged = previousPadding != _effectiveListViewPadding;
            while (_viewObjects.Count < requiredCount)
            {
                var gameObject = Instantiate(_viewObjectPrefab, _viewObjectParent);
                _viewObjects.Add(gameObject.GetComponent<TViewObject>());
                poolChanged = true;
            }

            return poolChanged;
        }

        private void RealignParentViewObjectBeforeRender()
        {
            CancelRealignBeforeRender();

            if (isActiveAndEnabled)
            {
                if (EnsureViewObjectPoolSize())
                {
                    PopulateViewObjects();
                }
                RealignParentViewObject(false);
            }
        }

        private void CancelRealignBeforeRender()
        {
            if (!_realignBeforeRender)
            {
                return;
            }

            Canvas.willRenderCanvases -= RealignParentViewObjectBeforeRender;
            _realignBeforeRender = false;
        }

        private void RealignParentViewObject(bool updateCanvas = true)
        {
            var parentRect = _viewObjectParent.GetComponent<RectTransform>();

            // On the first refresh, the viewport may still have its prefab dimensions because
            // Unity has not performed the canvas layout pass for this frame yet. The clamp below
            // must measure the final viewport, otherwise it is corrected only after the first
            // scroll triggers another refresh.
            if (updateCanvas)
            {
                Canvas.ForceUpdateCanvases();
            }

            // Show() can change a row's height. Resolve the vertical layout before
            // using those heights to center or clamp the pooled rows.
            LayoutRebuilder.ForceRebuildLayoutImmediate(parentRect);

            float topHeight = 0;
            float bottomHeight = 0;
            for (int i = 0; i < _viewObjects.Count; i++)
            {
                if (i < _effectiveListViewPadding)
                {
                    topHeight += _viewObjects[i].gameObject.GetComponent<RectTransform>().rect.height;
                }
                else if (i > _effectiveListViewPadding)
                {
                    bottomHeight += _viewObjects[i].gameObject.GetComponent<RectTransform>().rect.height;
                }
            }

            parentRect.anchoredPosition = new Vector2(0, (topHeight - bottomHeight) / 2);

            if (_viewList.Count == 0 || parentRect.parent is not RectTransform viewportRect)
            {
                return;
            }

            // If the entire list fits inside the viewport, keep it top-aligned. It cannot touch
            // both viewport edges, so this gives short lists a stable position as selection moves.
            int firstObjectIndex = _effectiveListViewPadding - SelectedIndex;
            int lastObjectIndex = firstObjectIndex + _viewList.Count - 1;
            if (firstObjectIndex >= 0 && lastObjectIndex < _viewObjects.Count)
            {
                var firstRect = _viewObjects[firstObjectIndex].GetComponent<RectTransform>();
                var lastRect = _viewObjects[lastObjectIndex].GetComponent<RectTransform>();
                var firstBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewportRect, firstRect);
                var lastBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewportRect, lastRect);
                float contentHeight = firstBounds.max.y - lastBounds.min.y;
                if (contentHeight <= viewportRect.rect.height)
                {
                    parentRect.anchoredPosition += Vector2.up * (viewportRect.rect.yMax - firstBounds.max.y);
                    return;
                }
            }

            // The pool keeps invisible rows on either side of the selected row so
            // it normally remains centered. At a real list boundary, offset that
            // pool just enough to keep the first/last row against the viewport.
            bool clampedToTop = false;
            if (SelectedIndex < _effectiveListViewPadding)
            {
                int firstVisibleObject = _effectiveListViewPadding - SelectedIndex;
                if (firstVisibleObject >= 0 && firstVisibleObject < _viewObjects.Count)
                {
                    var firstRect = _viewObjects[firstVisibleObject].GetComponent<RectTransform>();
                    var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewportRect, firstRect);
                    float offset = viewportRect.rect.yMax - bounds.max.y;
                    if (offset > 0f)
                    {
                        parentRect.anchoredPosition += Vector2.up * offset;
                        clampedToTop = true;
                    }
                }
            }

            // With variable-height rows, both ends can be inside the pooled range even when
            // the first row is still above the viewport. In that case the top branch has
            // nothing to clamp and must not prevent the bottom edge from being corrected.
            if (!clampedToTop && _viewList.Count - 1 - SelectedIndex < _effectiveListViewPadding)
            {
                int lastVisibleObject = _effectiveListViewPadding + (_viewList.Count - 1 - SelectedIndex);
                if (lastVisibleObject >= 0 && lastVisibleObject < _viewObjects.Count)
                {
                    var lastRect = _viewObjects[lastVisibleObject].GetComponent<RectTransform>();
                    var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewportRect, lastRect);
                    float offset = viewportRect.rect.yMin - bounds.min.y;
                    if (offset < 0f)
                    {
                        parentRect.anchoredPosition += Vector2.up * offset;
                    }
                }
            }
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (!CanScroll)
            {
                return;
            }

            if (Time.unscaledTime < _scrollTimer)
            {
                return;
            }

            var delta = eventData.scrollDelta.y * Time.deltaTime;

            // Don't scroll due to tiny noise
            if (Mathf.Approximately(delta, 0f))
            {
                return;
            }

            if (delta > 0f)
            {
                SelectedIndex--;
            }
            else
            {
                SelectedIndex++;
            }

            _scrollTimer = Time.unscaledTime + SCROLL_TIME;

            // Make sure scroll events don't continue to propagate so there are no more future surprises
            eventData.Use();
        }
    }
}
