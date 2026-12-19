using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Data
{
    public sealed class MenuStyleBinding : MonoBehaviour
    {
        private enum SurfaceRole
        {
            List,
            Detail,
            Help,
        }

        private enum TextRole
        {
            RowLabel,
            HelpHeading,
            HelpBody,
            TabLabel,
        }

        [SerializeField] private Image _surface;
        [SerializeField] private MenuColors _colors;
        [SerializeField] private SurfaceRole _surfaceRole;

        [SerializeField] private TMP_Text _label;
        [SerializeField] private MenuTypography _typography;
        [SerializeField] private TextRole _textRole;
        [SerializeField] private bool _useMutedText;

        private void OnEnable()
        {
            if (_surface != null)
            {
                if (_surfaceRole == SurfaceRole.List)
                {
                    _surface.sprite = _colors.ListBackground;
                }

                _surface.color = _surfaceRole switch
                {
                    SurfaceRole.List => _colors.ListBackgroundTint,
                    SurfaceRole.Detail => _colors.DetailBackground,
                    SurfaceRole.Help => _colors.HelpBackground,
                    _ => _surface.color,
                };
            }

            if (_label != null)
            {
                var style = _textRole switch
                {
                    TextRole.HelpHeading => _typography.HelpHeading,
                    TextRole.HelpBody => _typography.HelpBody,
                    TextRole.TabLabel => _typography.TabLabel,
                    _ => _typography.RowLabel,
                };
                style.Apply(_label);
                if (_useMutedText)
                {
                    _label.color = _colors.RowInactiveText;
                }
            }
        }
    }
}
