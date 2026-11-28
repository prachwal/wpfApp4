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
        if (hue == 0) return Gray(luminance);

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
            var gray = Gray(luminance);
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

        // Authentic Atari 800 NTSC GTIA YIQ hue wheel (hue 1 = gold at -45 deg, +25.7 deg/step -> hue 8/9 = Atari blue, hue 12 = green).
        var angle = (-45f + (hue - 1) * 25.714285f) * (MathF.Tau / 360f);
        var saturation = 0.28f;
        var i = saturation * MathF.Cos(angle);
        var q = saturation * MathF.Sin(angle);
        var red = level + 0.956f * i + 0.621f * q;
        var green = level - 0.272f * i - 0.647f * q;
        var blue = level - 1.106f * i + 1.703f * q;
        return (red, green, blue);
    }

    private static float Luma((float Red, float Green, float Blue) rgb) => 0.299f * rgb.Red + 0.587f * rgb.Green + 0.114f * rgb.Blue;

    private static uint Gray(int luminance)
    {
        var value = (uint)Math.Clamp((int)MathF.Round(luminance * (255f / 14f)), 0, 255);
        return 0xFF00_0000 | value << 16 | value << 8 | value;
    }

    private static uint Argb(float red, float green, float blue)
    {
        static uint Channel(float value) => (uint)Math.Clamp((int)(value * 255), 0, 255);
        return 0xFF00_0000 | Channel(red) << 16 | Channel(green) << 8 | Channel(blue);
    }
}
