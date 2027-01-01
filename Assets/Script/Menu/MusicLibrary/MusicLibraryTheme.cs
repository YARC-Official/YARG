using UnityEngine;

namespace YARG.Menu.MusicLibrary
{
    internal static class MusicLibraryTheme
    {
        private const float ADJUSTMENT_OPACITY = 0.75f;
        private const float DEGREES_PER_TURN = 360f;

        public static Color TextColor(Color original, MusicLibraryMode mode) => AdjustHue(
            original: original,
            hueShiftDegrees: GetHueShiftDegrees(mode));

        internal static Color AdjustHue(Color original, float hueShiftDegrees)
        {
            var normalizedDegrees = hueShiftDegrees % DEGREES_PER_TURN;
            if (normalizedDegrees == 0f)
            {
                return original;
            }

            Color.RGBToHSV(
                rgbColor: original,
                H: out var hue,
                S: out var saturation,
                V: out var value);
            var hueShift = normalizedDegrees / DEGREES_PER_TURN;
            var adjustedHue = Mathf.Repeat(t: hue + hueShift, length: 1f);
            var adjusted = Color.HSVToRGB(
                H: adjustedHue,
                S: saturation,
                V: value,
                hdr: true);
            adjusted.a = original.a;
            return Color.Lerp(a: original, b: adjusted, t: ADJUSTMENT_OPACITY);
        }

        private static float GetHueShiftDegrees(MusicLibraryMode mode) => mode switch
        {
            MusicLibraryMode.Practice => -65f,
            MusicLibraryMode.History => -170f,
            _ => 0f
        };
    }
}
