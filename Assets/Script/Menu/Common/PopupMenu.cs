using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.Navigation;

namespace YARG.Menu.Common
{
    public abstract class PopupMenu : MonoBehaviour
    {
        [SerializeField]
        private PopupMenuItem _menuItemPrefab;

        [Space]
        [SerializeField]
        private GameObject _header;
        [SerializeField]
        private TextMeshProUGUI _headerText;

        [Space]
        [SerializeField]
        private Transform _container;
        [SerializeField]
        private NavigationGroup _navGroup;

        private ScrollRect _scrollRect;

        public bool IsOpen => gameObject.activeSelf;

        protected NavigationGroup NavGroup => _navGroup;

        /// <summary>Localization root for items created with <see cref="CreateItem(string, UnityAction)"/>.</summary>
        protected abstract string ItemKeyRoot { get; }

        /// <summary>Localization root for headers created with <see cref="SetLocalizedHeader"/>.</summary>
        protected virtual string HeaderKeyRoot => null;

        protected virtual void Awake()
        {
            _scrollRect = _navGroup.GetComponent<ScrollRect>();
        }

        /// <summary>
        /// Whether the music player may stay visible while this popup is open. Null leaves the
        /// current state untouched, which keeps the player from being restarted on every open/close.
        /// </summary>
        protected virtual bool? AllowsMusicPlayer => false;

        protected virtual void OnEnable()
        {
            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                NavigationScheme.Entry.NavigateUp,
                NavigationScheme.Entry.NavigateDown,
                NavigationScheme.Entry.NavigateSelect,
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Back)
            }, AllowsMusicPlayer));

            OnOpened();
        }

        protected virtual void OnDisable()
        {
            Navigator.Instance?.PopScheme();
            OnClosed();
        }

        public void Open()
        {
            gameObject.SetActive(true);
        }

        public void Close()
        {
            gameObject.SetActive(false);
        }

        protected abstract void OnOpened();

        protected virtual void OnClosed()
        {
        }

        protected virtual void Back()
        {
            Close();
        }

        /// <summary>Clears the current items and their navigation entries before a rebuild.</summary>
        protected void BeforeItems()
        {
            _navGroup.ClearNavigatables();
            ClearItems();
        }

        /// <summary>Finishes a rebuild by resetting the scroll position and selecting the first item.</summary>
        protected void AfterItems()
        {
            ResetScroll();
            _navGroup.SelectFirst();
        }

        protected void ClearItems()
        {
            for (int i = _container.childCount - 1; i >= 0; i--)
            {
                var child = _container.GetChild(i);
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }
        }

        protected void SetLocalizedHeader(string localizeKey)
        {
            SetHeader(Localize.Key(HeaderKeyRoot, localizeKey));
        }

        protected void SetHeader(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                _header.SetActive(false);
            }
            else
            {
                _header.SetActive(true);
                _headerText.text = text;
            }
        }

        protected void CreateItem(string localizeKey, UnityAction action)
        {
            var localized = Localize.Key(ItemKeyRoot, localizeKey);
            AddItem(localizeKey, localized, action);
        }

        protected void CreateItem(string localizeKey, string formatArg, UnityAction action)
        {
            var localized = Localize.KeyFormat((ItemKeyRoot, localizeKey), formatArg);
            AddItem(localizeKey, localized, action);
        }

        protected void CreateItem(string localizeKey, UnityAction action, bool inUse)
        {
            AddItem(localizeKey, Localize.Key(ItemKeyRoot, localizeKey), action, inUse);
        }

        protected void CreateItemUnlocalized(string body, UnityAction action, bool inUse = false)
        {
            AddItem(null, body, action, inUse);
        }

        /// <summary>
        /// Adds a created item to the popup. Subclasses can override this to defer or reorder items.
        /// </summary>
        protected virtual void AddItem(string key, string body, UnityAction action, bool inUse = false)
        {
            InstantiateItem(body, action, inUse);
        }

        protected void InstantiateItem(string body, UnityAction action, bool inUse = false)
        {
            var btn = Instantiate(_menuItemPrefab, _container);
            btn.Initialize(body, action, inUse);
            OnItemCreated(btn);
            _navGroup.AddNavigatable(btn.Button);
        }

        protected virtual void OnItemCreated(PopupMenuItem item)
        {
        }

        protected void ResetScroll()
        {
            if (_scrollRect == null) return;

            Canvas.ForceUpdateCanvases();

            if (_container is RectTransform containerTransform)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(containerTransform);
                containerTransform.anchoredPosition = containerTransform.anchoredPosition.WithY(0f);
            }

            _scrollRect.verticalNormalizedPosition = 1f;
        }

        protected void CenterSelectedItem()
        {
            if (_scrollRect == null ||
                _navGroup.SelectedBehaviour?.transform is not RectTransform selectedTransform ||
                _container is not RectTransform containerTransform)
            {
                return;
            }

            Canvas.ForceUpdateCanvases();

            var viewportTransform = _scrollRect.viewport != null
                ? _scrollRect.viewport
                : _scrollRect.transform as RectTransform;
            if (viewportTransform == null) return;

            var viewportBounds = new Bounds(viewportTransform.rect.center, viewportTransform.rect.size);
            var selectedBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                viewportTransform, selectedTransform);

            float centeredPosition = containerTransform.anchoredPosition.y +
                viewportBounds.center.y - selectedBounds.center.y;
            float scrollableHeight = _scrollRect.ScrollableHeight();
            containerTransform.anchoredPosition = containerTransform.anchoredPosition.WithY(
                Mathf.Clamp(centeredPosition, 0f, scrollableHeight));
        }
    }
}
