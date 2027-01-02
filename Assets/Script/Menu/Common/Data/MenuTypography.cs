using System;
using TMPro;
using UnityEngine;

namespace YARG.Menu.Data
{
    [CreateAssetMenu(fileName = "MenuTypography", menuName = "YARG/Menu Typography")]
    public sealed class MenuTypography : ScriptableObject
    {
        [Serializable]
        public struct TextStyle
        {
            public TMP_FontAsset Font;
            public Material Material;
            [Min(1)]
            public float Size;
            public FontWeight Weight;

            public void Apply(TMP_Text label, float? fixedFontSize = null)
            {
                label.font = Font;
                label.fontSharedMaterial = Material;
                var size = fixedFontSize ?? Size;
                if (fixedFontSize.HasValue)
                {
                    label.enableAutoSizing = false;
                }
                label.fontSizeMax = size;
                label.fontSizeMin = Mathf.Min(label.fontSizeMin, size);
                label.fontSize = size;
                label.fontWeight = Weight;
            }
        }

        public TextStyle RowLabel;
        public TextStyle SettingLabel;
        public TextStyle HelpHeading;
        public TextStyle HelpBody;
        public TextStyle TabLabel;
    }
}
