namespace WpfApp4.Emu.ChipDemos.Picture;

/// <summary>Obraz ARGB (0xFFRRGGBB, wiersz po wierszu) – wejście koderów trybów graficznych; niezależny od WPF (dekodowanie plików robi warstwa UI).</summary>
public sealed class PictureImage
{
    public PictureImage(int width, int height, uint[] argb)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(argb);
        if (argb.Length != width * height) throw new ArgumentException($"Oczekiwano {width * height} pikseli.", nameof(argb));
        Width = width;
        Height = height;
        Argb = argb;
    }

    public int Width { get; }

    public int Height { get; }

    public uint[] Argb { get; }

    public uint this[int x, int y] => Argb[y * Width + x];

    /// <summary>
    /// Dopasowuje obraz do pola <paramref name="width"/> × <paramref name="height"/> pikseli trybu z zachowaniem proporcji obrazu na ekranie:
    /// <paramref name="pixelAspect"/> = szerokość / wysokość piksela trybu (np. 0,83 dla CGA 320×200 na ekranie 4:3). Resztę pola wypełnia czerń.
    /// Zmniejszanie uśrednia obszar źródłowy każdego piksela.
    /// </summary>
    public PictureImage Fit(int width, int height, double pixelAspect = 1.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelAspect);
        var scale = Math.Min(width * pixelAspect / Width, (double)height / Height);
        var targetWidth = Math.Clamp((int)Math.Round(Width * scale / pixelAspect), 1, width);
        var targetHeight = Math.Clamp((int)Math.Round(Height * scale), 1, height);
        var resized = Resize(targetWidth, targetHeight);

        var canvas = new uint[width * height];
        Array.Fill(canvas, 0xFF000000u);
        var left = (width - targetWidth) / 2;
        var top = (height - targetHeight) / 2;
        for (var y = 0; y < targetHeight; y++)
            Array.Copy(resized, y * targetWidth, canvas, (top + y) * width + left, targetWidth);
        return new PictureImage(width, height, canvas);
    }

    private uint[] Resize(int targetWidth, int targetHeight)
    {
        var result = new uint[targetWidth * targetHeight];
        for (var ty = 0; ty < targetHeight; ty++)
        {
            var y0 = (int)((long)ty * Height / targetHeight);
            var y1 = Math.Max(y0 + 1, (int)((long)(ty + 1) * Height / targetHeight));
            for (var tx = 0; tx < targetWidth; tx++)
            {
                var x0 = (int)((long)tx * Width / targetWidth);
                var x1 = Math.Max(x0 + 1, (int)((long)(tx + 1) * Width / targetWidth));
                long r = 0, g = 0, b = 0;
                for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    var pixel = Argb[y * Width + x];
                    r += (pixel >> 16) & 0xFF;
                    g += (pixel >> 8) & 0xFF;
                    b += pixel & 0xFF;
                }
                var count = (y1 - y0) * (x1 - x0);
                result[ty * targetWidth + tx] = 0xFF000000u | (uint)((r / count) << 16) | (uint)((g / count) << 8) | (uint)(b / count);
            }
        }
        return result;
    }

    /// <summary>
    /// Deterministyczny obraz testowy: słupki kolorów, rampa szarości, płynny gradient RGB z okręgiem i przekątną.
    /// Pokrywa pełne kolory, półtony i ostre krawędzie, więc nadaje się do kontroli koderów każdego trybu.
    /// </summary>
    public static PictureImage TestPattern(int width = 320, int height = 240)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 8);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 8);
        uint[] bars = [0xFFFFFFFF, 0xFFFFFF00, 0xFF00FFFF, 0xFF00FF00, 0xFFFF00FF, 0xFFFF0000, 0xFF0000FF, 0xFF000000];
        var pixels = new uint[width * height];
        var barsEnd = height * 2 / 5;
        var rampEnd = height * 3 / 5;
        var centerX = width / 2.0;
        var centerY = (rampEnd + height) / 2.0;
        var radius = Math.Min(width, height - rampEnd) * 0.4;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            uint color;
            if (y < barsEnd) color = bars[x * bars.Length / width];
            else if (y < rampEnd)
            {
                var level = (uint)(x * 255 / Math.Max(1, width - 1));
                color = 0xFF000000u | (level << 16) | (level << 8) | level;
            }
            else
            {
                var r = (uint)(x * 255 / Math.Max(1, width - 1));
                var g = (uint)((y - rampEnd) * 255 / Math.Max(1, height - rampEnd - 1));
                var b = 255 - r;
                color = 0xFF000000u | (r << 16) | (g << 8) | b;
                var distance = Math.Sqrt(((x - centerX) * (x - centerX)) + ((y - centerY) * (y - centerY)));
                if (Math.Abs(distance - radius) < 1.5 || Math.Abs((x - (y - rampEnd) * width / (double)(height - rampEnd))) < 1.0) color = 0xFFFFFFFF;
            }
            pixels[y * width + x] = color;
        }
        return new PictureImage(width, height, pixels);
    }
}
