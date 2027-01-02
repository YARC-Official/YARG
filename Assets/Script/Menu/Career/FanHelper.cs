using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Random = System.Random;

namespace YARG.Menu.Career
{
    public static class FanHelper
    {
        public const float FAN_ASPECT = 0.5f;

        private static readonly Color BACK_ROW_COLOR = new(0.42f, 0.52f, 0.68f);
        private const float MAX_TILT = 4f;

        private static readonly uint[][] SKIN_TONES =
        {
            new uint[] { 0xFFD9C6, 0xFFDAC2, 0xFFD9BF, 0xFFD5BD },
            new uint[] { 0xFFCEAA, 0xFFC5A2, 0xF8B596, 0xEDA88E, 0xE49A82 },
            new uint[] { 0xBA765D, 0xBA7152, 0xB86A48, 0xB0643F, 0xB15C36 },
            new uint[] { 0x8C4924, 0x884A28, 0x824A2C, 0x7B4E2F, 0x754A31 },
            new uint[] { 0x533522, 0x4C2F1E, 0x432A1C, 0x3A2417, 0x321C14 },
        };

        private static readonly uint[] NATURAL_HAIR =
        {
            0x302D2D, 0x4A3428, 0x845C3E, 0x98482A, 0xE26F36, 0xD2AE73, 0xFFD98E, 0xFFF4D9, 0xC0C0C0,
        };

        private static readonly uint[] DYED_HAIR = { 0xF03248, 0x3A74FF, 0x4FDA5C, 0xFF66AF, 0x984FF0 };

        private static readonly uint[] SHIRTS =
        {
            0x2A2A30, 0x2A2A30, 0x484850, 0xFFFFFF, 0xD23232, 0x2A3C70, 0x3770D2, 0x3A7044, 0x762634,
            0xFAC034, 0x623A8A, 0xACACB4,
        };

        private static readonly uint[] JACKETS = { 0x2D2D30, 0x2D2D30, 0x70482D, 0x4E70A5, 0x626941, 0x982626 };
        private static readonly uint[] PANTS = { 0x416498, 0x2D3C5C, 0x2A2A30, 0x6A6A70, 0xAC9870 };
        private static readonly uint[] METALS = { 0xF0F0FA, 0xFFD242, 0x707078, 0x343434 };

        private static readonly (string Part, double Chance, Func<Random, uint[]> Palette)[] FAN_PARTS =
        {
            ("Body", 1, random => SKIN_TONES[random.Next(SKIN_TONES.Length)]),
            ("Pants", 1, _ => PANTS),
            ("Shirt", 0.85, _ => SHIRTS),
            ("Jacket", 0.3, _ => JACKETS),
            ("Bling.Wristbands", 0.25, _ => METALS),
            ("Mouth", 1, null),
            ("Bling.NoseRing", 0.12, _ => METALS),
            ("Bling.Snakebites", 0.1, _ => METALS),
            ("Hair", 0.88, random => random.NextDouble() < 0.15 ? DYED_HAIR : NATURAL_HAIR),
            ("Bling.Glasses", 0.15, null),
        };

        public static ILookup<string, Sprite> GroupSpritesByPart(Sprite[] fanSprites)
        {
            return fanSprites.ToLookup(sprite => sprite.name.TrimEnd(".0123456789".ToCharArray()));
        }

        public static RectTransform CreateFan(Transform crowd, ILookup<string, Sprite> spritesByPart, Random random,
            float rowDepth, float fanHeight)
        {
            var rect = new GameObject("Fan", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(crowd, false);
            rect.SetAsFirstSibling();
            DressFan(rect, spritesByPart, random, Color.Lerp(Color.white, BACK_ROW_COLOR, rowDepth));
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0f);
            rect.sizeDelta = new Vector2(fanHeight * FAN_ASPECT, fanHeight);
            rect.localScale = new Vector3(random.Next(2) == 0 ? 1f : -1f, 1f, 1f);
            rect.localRotation = Quaternion.Euler(0f, 0f, RandomBetweenMinusOneAndOne(random) * MAX_TILT);
            return rect;
        }

        private static void DressFan(RectTransform fan, ILookup<string, Sprite> spritesByPart, Random random,
            Color tint)
        {
            foreach (var (part, chance, palette) in FAN_PARTS)
            {
                var sprites = spritesByPart[part].ToArray();
                if (sprites.Length == 0 || random.NextDouble() >= chance)
                {
                    continue;
                }

                var layer = new GameObject(part, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                layer.rectTransform.SetParent(fan, false);
                layer.rectTransform.anchorMin = Vector2.zero;
                layer.rectTransform.anchorMax = Vector2.one;
                layer.rectTransform.sizeDelta = Vector2.zero;
                layer.sprite = sprites[random.Next(sprites.Length)];
                layer.useSpriteMesh = true;
                layer.raycastTarget = false;
                layer.color = palette is null ? tint : tint * PickRandomPaletteColor(palette(random), random);
            }
        }

        private static Color PickRandomPaletteColor(uint[] palette, Random random)
        {
            var rgb = palette[random.Next(palette.Length)];
            return new Color32((byte) (rgb >> 16), (byte) (rgb >> 8), (byte) rgb, 255);
        }

        public static float RandomBetweenMinusOneAndOne(Random random)
        {
            return (float) random.NextDouble() * 2f - 1f;
        }
    }
}