namespace WpfApp4.Emu.ChipDemos.Picture;

/// <summary>
/// Tryb graficzny układu, w którym da się pokazać obraz. Koder dostaje obraz dopasowany do <see cref="Width"/> × <see cref="Height"/>,
/// kwantyzuje go do możliwości trybu (paleta, ograniczenia komórek), zapisuje do VRAM i rejestrów <b>prawdziwego układu</b>,
/// a ramkę renderuje sam układ. Wynik zawiera też oczekiwany obraz po kwantyzacji, żeby test mógł porównać go piksel po pikselu z ramką układu.
/// </summary>
public abstract class PictureMode
{
    /// <summary>Krótki identyfikator trybu w obrębie układu (np. "g2", "hires").</summary>
    public abstract string Id { get; }

    /// <summary>Nazwa dla człowieka z rozdzielczością i kolorami (np. "Graphics II 256×192, 2 kolory na 8×1").</summary>
    public abstract string Title { get; }

    /// <summary>Rozdzielczość obrazu w pikselach trybu (np. 160 dla multicolor VIC-II, choć piksele są podwójne na ekranie).</summary>
    public abstract int Width { get; }

    public abstract int Height { get; }

    /// <summary>Szerokość / wysokość piksela trybu na ekranie 4:3 (1 = kwadratowy); steruje proporcjami obrazu przy dopasowaniu.</summary>
    public virtual double PixelAspect => 1.0;

    /// <summary>Dopasowuje dowolny obraz do rozdzielczości i proporcji trybu.</summary>
    public PictureImage Fit(PictureImage source) => source.Fit(Width, Height, PixelAspect);

    /// <summary>Koduje obraz (już dopasowany: <see cref="Fit"/>) w pamięci nowego układu i renderuje ramkę.</summary>
    public abstract PictureRender Render(PictureImage fitted, Dither dither);
}

/// <summary>
/// Wynik <see cref="PictureMode.Render"/>: ramka układu (ARGB) oraz położenie obrazu w ramce.
/// Piksel trybu (x, y) zajmuje w ramce prostokąt <see cref="ScaleX"/> × <see cref="ScaleY"/> od (<see cref="OriginX"/> + x·ScaleX, <see cref="OriginY"/> + y·ScaleY).
/// </summary>
public sealed record PictureRender(DemoFrame Frame, int OriginX, int OriginY, int ScaleX, int ScaleY, int Width, int Height, uint[] Expected)
{
    /// <summary>Liczba pikseli trybu, których kolor w ramce układu różni się od oczekiwanego po kwantyzacji (0 = układ pokazał dokładnie to, co zakodowano).</summary>
    public int Mismatches()
    {
        var count = 0;
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var expected = Expected[y * Width + x];
            var bad = false;
            for (var sy = 0; sy < ScaleY && !bad; sy++)
            for (var sx = 0; sx < ScaleX && !bad; sx++)
            {
                var fx = OriginX + (x * ScaleX) + sx;
                var fy = OriginY + (y * ScaleY) + sy;
                bad = fx >= Frame.Width || fy >= Frame.Height || Frame.Pixels[fy * Frame.Width + fx] != expected;
            }
            if (bad) count++;
        }
        return count;
    }
}
