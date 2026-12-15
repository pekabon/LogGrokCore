using System;
using System.Windows.Media;

namespace LogGrokCore.Colors
{
    // WCAG 2.1 contrast helpers. The functions are pure.
    public static class ColorContrast
    {
        private const double MinimumContrast = 4.5;
        private const double LightnessStep = 0.02;
        private const double LightThreshold = 0.5;

        // The relative luminance of WCAG 2.1.
        public static double RelativeLuminance(Color color)
        {
            return 0.2126 * LinearChannel(color.R)
                 + 0.7152 * LinearChannel(color.G)
                 + 0.0722 * LinearChannel(color.B);
        }

        // The contrast ratio of WCAG 2.1. The order of the colors does not matter.
        public static double ContrastRatio(Color first, Color second)
        {
            var firstLuminance = RelativeLuminance(first);
            var secondLuminance = RelativeLuminance(second);
            var lighter = Math.Max(firstLuminance, secondLuminance);
            var darker = Math.Min(firstLuminance, secondLuminance);
            return (lighter + 0.05) / (darker + 0.05);
        }

        // Returns the foreground when its contrast with the background is 4.5 or more.
        // Otherwise it increases the lightness in HSL in steps of 0.02 and keeps the hue
        // and the saturation, until the contrast is 4.5 or more. White is the limit.
        public static Color AdjustForeground(Color foreground, Color background)
        {
            if (ContrastRatio(foreground, background) >= MinimumContrast)
            {
                return foreground;
            }

            RgbToHsl(foreground, out var hue, out var saturation, out var lightness);
            while (lightness < 1.0 && ContrastRatio(foreground, background) < MinimumContrast)
            {
                lightness = Math.Min(lightness + LightnessStep, 1.0);
                foreground = HslToRgb(hue, saturation, lightness);
            }

            return foreground;
        }

        // The color is light when its relative luminance is 0.5 or more.
        public static bool IsLight(Color color)
        {
            return RelativeLuminance(color) >= LightThreshold;
        }

        private static double LinearChannel(byte channel)
        {
            var normalized = channel / 255.0;
            return normalized <= 0.03928
                ? normalized / 12.92
                : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }

        private static void RgbToHsl(Color color, out double hue, out double saturation, out double lightness)
        {
            double r = color.R / 255.0;
            double g = color.G / 255.0;
            double b = color.B / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            lightness = (max + min) / 2.0;
            if (max == min)
            {
                hue = 0.0;
                saturation = 0.0;
                return;
            }

            var delta = max - min;
            saturation = lightness > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
            if (max == r) hue = (g - b) / delta + (g < b ? 6.0 : 0.0);
            else if (max == g) hue = (b - r) / delta + 2.0;
            else hue = (r - g) / delta + 4.0;
            hue /= 6.0;
        }

        private static Color HslToRgb(double hue, double saturation, double lightness)
        {
            if (saturation == 0.0)
            {
                return FromChannels(lightness, lightness, lightness);
            }

            var q = lightness < 0.5
                ? lightness * (1.0 + saturation)
                : lightness + saturation - lightness * saturation;
            var p = 2.0 * lightness - q;
            return FromChannels(
                HueToChannel(p, q, hue + 1.0 / 3.0),
                HueToChannel(p, q, hue),
                HueToChannel(p, q, hue - 1.0 / 3.0));
        }

        private static double HueToChannel(double p, double q, double t)
        {
            if (t < 0.0) t += 1.0;
            if (t > 1.0) t -= 1.0;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 1.0 / 2.0) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }

        private static Color FromChannels(double r, double g, double b)
        {
            return Color.FromRgb(ToByte(r), ToByte(g), ToByte(b));
        }

        private static byte ToByte(double value)
        {
            return (byte)Math.Round(Math.Max(0.0, Math.Min(1.0, value)) * 255.0);
        }
    }
}
