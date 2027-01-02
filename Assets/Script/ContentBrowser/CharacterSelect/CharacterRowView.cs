using System.Collections.Generic;
using UnityEngine;
using YARG.Menu.ListMenu;

namespace YARG.ContentBrowser.CharacterSelect
{
    public sealed class CharacterRowView : ViewObject<CharacterRow>
    {
        [SerializeField]
        private CharacterAssignmentBadgeView _assignmentBadgeTemplate;

        private readonly List<CharacterAssignmentBadgeView> _badges = new();

        public void SelectCharacter() => ViewType?.Select();

        public override void Show(bool selected, CharacterRow viewType)
        {
            base.Show(selected, viewType);

            var badgeIndex = 0;
            foreach (var badge in viewType.Badges)
            {
                if (badgeIndex == _badges.Count)
                {
                    _badges.Add(Instantiate(
                        original: _assignmentBadgeTemplate,
                        parent: _assignmentBadgeTemplate.transform.parent));
                }

                _badges[badgeIndex++].Show(badge);
            }

            for (; badgeIndex < _badges.Count; badgeIndex++)
            {
                _badges[badgeIndex].gameObject.SetActive(false);
            }
        }
    }
}
