using UnityEngine;

namespace YARG.Menu.MusicLibrary
{
    internal static class MusicLibraryTheme
    {
        private const float HISTORY_TINT_OPACITY = 0.90f;
        private const float PRACTICE_TINT_OPACITY = 0.60f;

        public static Color TextColor(Color original, MusicLibraryMode mode)
        {
            if (mode == MusicLibraryMode.QuickPlay)
            {
                return original;
            }

            var isHistory = mode == MusicLibraryMode.History;
            var hueShift = isHistory ? -170f / 360f : -65f / 360f;
            var chromaScale = isHistory ? 1.00f : 0.85f;
            var opacity = isHistory ? HISTORY_TINT_OPACITY : PRACTICE_TINT_OPACITY;
            Color.RGBToHSV(original, out var hue, out var saturation, out var value);
            var chroma = value * saturation;
            var lightness = value - chroma / 2f;
            var adjustedChroma = chroma * chromaScale;
            var adjustedHue = Mathf.Repeat(hue + hueShift, 1f);
            var hueColor = Color.HSVToRGB(adjustedHue, 1f, 1f);
            var minimum = lightness - adjustedChroma / 2f;
            var adjusted = new Color(
                r: minimum + hueColor.r * adjustedChroma,
                g: minimum + hueColor.g * adjustedChroma,
                b: minimum + hueColor.b * adjustedChroma,
                a: original.a);
            return Color.Lerp(original, adjusted, opacity);
        }
    }
}
