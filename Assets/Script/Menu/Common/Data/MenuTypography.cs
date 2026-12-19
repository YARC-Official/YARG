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

            public void Apply(TMP_Text label)
            {
                label.font = Font;
                label.fontSharedMaterial = Material;
                label.fontSizeMax = Size;
                label.fontSizeMin = Mathf.Min(label.fontSizeMin, Size);
                label.fontSize = Size;
                label.fontWeight = Weight;
            }
        }

        public TextStyle RowLabel;
        public TextStyle HelpHeading;
        public TextStyle HelpBody;
        public TextStyle TabLabel;
    }
}
