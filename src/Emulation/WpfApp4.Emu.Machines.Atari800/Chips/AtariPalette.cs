namespace WpfApp4.Emu.Machines.Atari800.Chips;

public static class AtariPalette
{
    private static readonly float[] PalHueAngles = [
        0, 135, 112.5f, 90, 67.5f, 45, 22.5f, 337.5f,
        315, 292.5f, 270, 225, 202.5f, 180, 157.5f, 135
    ];

    public static uint ToArgb(byte color, bool preserveLowLuminanceBit = false, bool pal = false)
    {
        var hue = (color >> 4) & 0x0F;
        var luminance = color & (preserveLowLuminanceBit ? 0x0F : 0x0E);
        if (hue == 0) return Gray(luminance, preserveLowLuminanceBit);

        var (red, green, blue) = ToRgb(color, pal, preserveLowLuminanceBit);
        return Argb(red, green, blue);
    }

    public static uint BlendPalChroma(byte previousColor, byte currentColor,
        bool previousPreserveLowLuminanceBit = false, bool currentPreserveLowLuminanceBit = false)
    {
        var previous = ToRgb(previousColor, pal: true, preserveLowLuminanceBit: previousPreserveLowLuminanceBit);
        var current = ToRgb(currentColor, pal: true, preserveLowLuminanceBit: currentPreserveLowLuminanceBit);
        var previousLuma = Luma(previous);
        var currentLuma = Luma(current);

        return Argb(
            currentLuma + ((previous.Red - previousLuma) + (current.Red - currentLuma)) * 0.5f,
            currentLuma + ((previous.Green - previousLuma) + (current.Green - currentLuma)) * 0.5f,
            currentLuma + ((previous.Blue - previousLuma) + (current.Blue - currentLuma)) * 0.5f);
    }

    private static (float Red, float Green, float Blue) ToRgb(byte color, bool pal, bool preserveLowLuminanceBit)
    {
        var hue = (color >> 4) & 0x0F;
        var luminance = color & (preserveLowLuminanceBit ? 0x0F : 0x0E);
        if (hue == 0)
        {
            var gray = Gray(luminance, preserveLowLuminanceBit);
            var value = ((gray >> 16) & 0xFF) / 255f;
            return (value, value, value);
        }

        var level = luminance / 15f;
        if (pal)
        {
            var palAngle = PalHueAngles[hue] * (MathF.Tau / 360f);
            var u = 0.28f * MathF.Cos(palAngle);
            var v = 0.28f * MathF.Sin(palAngle);
            return (level + 1.140f * v, level - 0.395f * u - 0.581f * v, level + 2.032f * u);
        }

        // NTSC GTIA YIQ hue wheel as in atari800 colours_ntsc.c: hue 1 at the colour burst angle 303 deg (-57 deg), then
        // 26.8 deg per step ("chosen to match color names given in GTIA.PDF"). 14 steps give 375 deg, so hues 1 and 15
        // differ by 15 deg; a 360/14 step would make them identical.
        var angle = (-57f + (hue - 1) * 26.8f) * (MathF.Tau / 360f);
        var saturation = 0.28f;
        var i = saturation * MathF.Cos(angle);
        var q = saturation * MathF.Sin(angle);
        var red = level + 0.956f * i + 0.621f * q;
        var green = level - 0.272f * i - 0.647f * q;
        var blue = level - 1.106f * i + 1.703f * q;
        return (red, green, blue);
    }

    private static float Luma((float Red, float Green, float Blue) rgb) => 0.299f * rgb.Red + 0.587f * rgb.Green + 0.114f * rgb.Blue;

    // Zwykła paleta ma 8 jasności (0, 2, ..., 14); GTIA 9 zachowuje bit 0 i daje 16 jasności (0..15), więc skala 255/15.
    private static uint Gray(int luminance, bool preserveLowLuminanceBit)
    {
        var value = (uint)Math.Clamp((int)MathF.Round(luminance * (255f / (preserveLowLuminanceBit ? 15f : 14f))), 0, 255);
        return 0xFF00_0000 | value << 16 | value << 8 | value;
    }

    private static uint Argb(float red, float green, float blue)
    {
        static uint Channel(float value) => (uint)Math.Clamp((int)(value * 255), 0, 255);
        return 0xFF00_0000 | Channel(red) << 16 | Channel(green) << 8 | Channel(blue);
    }
}
