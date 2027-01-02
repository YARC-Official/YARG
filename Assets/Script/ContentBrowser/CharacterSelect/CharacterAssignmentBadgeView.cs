using UnityEngine;
using UnityEngine.UI;

namespace YARG.ContentBrowser.CharacterSelect
{
    public sealed class CharacterAssignmentBadgeView : MonoBehaviour
    {
        [SerializeField]
        private Image _icon;
        [SerializeField]
        private Mask _profileMask;

        public void Show(CharacterAssignmentBadge badge)
        {
            _profileMask.graphic.enabled = badge.IsProfile;
            _profileMask.enabled = badge.IsProfile;
            _icon.sprite = badge.Icon;
            _icon.rectTransform.localScale = new Vector3(x: 1f, y: badge.FlipVertically ? -1f : 1f, z: 1f);
            gameObject.SetActive(true);
        }
    }
}
