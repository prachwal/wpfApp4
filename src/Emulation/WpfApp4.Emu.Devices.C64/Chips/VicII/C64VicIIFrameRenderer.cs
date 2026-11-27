namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Klatka wyjścia wideo VIC-II: prostokąt okna obrazu w indeksach kolorów.</summary>
/// <remarks>
/// Klatka jest wycinkiem okna obrazu, a nie całej linii rastra: szerokość to stały odcinek wyjścia
/// sekwencera (320 pikseli), który <c>CSEL</c> tylko zasłania borderem, a wysokość to odcinek między
/// progiem górnym i dolnym wybranym przez <c>RSEL</c>. Dzięki temu współrzędne w klatce odpowiadają
/// kolumnie i wierszowi obrazu, a nie pozycji w linii licznika X.
/// </remarks>
public sealed class C64VicIIFrame
{
    private readonly C64VicIIVideoPixel[] _pixels;
    private readonly int _visibleWidth;
    private readonly int _visibleHeight;

    /// <summary>Tworzy klatkę, przejmując własność tablicy pikseli: wywołujący nie może jej później zmieniać.</summary>
    /// <exception cref="ArgumentException">Liczba pikseli nie równa się szerokość × wysokość.</exception>
    public C64VicIIFrame(
        int width,
        int height,
        C64VicIIVideoPixel[] pixels,
        C64VicIIMode mode,
        byte borderColor,
        C64VicIIBackground background,
        int rasterLinesPerFrame,
        int visibleWidth = C64VicIIFrameRenderer.VisibleWidth,
        int visibleHeight = C64VicIIFrameRenderer.VisibleHeight)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (pixels.Length != checked(width * height))
            throw new ArgumentException("The pixel array must contain exactly width × height pixels.", nameof(pixels));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(visibleWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(visibleHeight);

        Width = width;
        Height = height;
        _visibleWidth = visibleWidth;
        _visibleHeight = visibleHeight;
        _pixels = pixels;
        Mode = mode;
        BorderColor = borderColor;
        Background = background;
        RasterLinesPerFrame = rasterLinesPerFrame;
    }

    /// <summary>Szerokość okna obrazu w pikselach.</summary>
    public int Width { get; }

    /// <summary>Wysokość okna obrazu w pikselach.</summary>
    public int Height { get; }

    /// <summary>Tryb grafiki, w którym klatka została wyrenderowana.</summary>
    public C64VicIIMode Mode { get; }

    /// <summary>Kolor borderu <c>$D020</c> użyty w klatce.</summary>
    public byte BorderColor { get; }

    /// <summary>Rejestry tła <c>$D021</c>–<c>$D024</c> użyte w klatce.</summary>
    public C64VicIIBackground Background { get; }

    /// <summary>Liczba linii rastra w klatce, z której powstał ten wycinek.</summary>
    public int RasterLinesPerFrame { get; }

    /// <summary>Suma masek kolizji sprite–sprite z całej klatki.</summary>
    public byte SpriteSpriteCollisions { get; internal set; }

    /// <summary>Suma masek kolizji sprite–grafika z całej klatki.</summary>
    public byte SpriteDataCollisions { get; internal set; }

    /// <summary>Szerokość widocznego obszaru (ramka + okno), czyli <see cref="C64VicIIFrameRenderer.VisibleWidth"/>.</summary>
    public int VisibleWidth => _visibleWidth;

    /// <summary>Wysokość widocznego obszaru (ramka + okno), czyli <see cref="C64VicIIFrameRenderer.VisibleHeight"/>.</summary>
    public int VisibleHeight => _visibleHeight;

    /// <summary>
    /// Piksele widocznego obszaru PAL wraz z ramką, po <see cref="VisibleWidth"/> na wiersz. To one pokazują grafikę
    /// i sprite'y w otwartej ramce (np. panel River Raid pod oknem); pusta, gdy klatka nie pochodzi z kompozytora linii.
    /// </summary>
    public ReadOnlyMemory<C64VicIIVideoPixel> VisiblePixels { get; internal init; }

    /// <summary>Piksele w kolejności wierszy, po <see cref="Width"/> na wiersz.</summary>
    public ReadOnlyMemory<C64VicIIVideoPixel> Pixels => _pixels;

    /// <summary>Piksel o wskazanej kolumnie i wierszu.</summary>
    /// <param name="x">Kolumna 0–<see cref="Width"/>-1.</param>
    /// <param name="y">Wiersz 0–<see cref="Height"/>-1.</param>
    /// <exception cref="ArgumentOutOfRangeException">Współrzędna wypada poza klatkę.</exception>
    public C64VicIIVideoPixel this[int x, int y] => _pixels[Index(x, y)];

    /// <summary>Indeks piksela w tablicy dla współrzędnych klatki.</summary>
    /// <param name="x">Kolumna 0–<see cref="Width"/>-1.</param>
    /// <param name="y">Wiersz 0–<see cref="Height"/>-1.</param>
    /// <exception cref="ArgumentOutOfRangeException">Współrzędna wypada poza klatkę.</exception>
    public int Index(int x, int y)
    {
        if (x < 0 || x >= Width)
            throw new ArgumentOutOfRangeException(nameof(x), x, "Column is outside the frame.");
        if (y < 0 || y >= Height)
            throw new ArgumentOutOfRangeException(nameof(y), y, "Row is outside the frame.");
        return (y * Width) + x;
    }
}

/// <summary>Renderuje klatkę przez uruchomienie pełnego rastra i złożenie każdej linii.</summary>
/// <remarks>
/// To jedyne miejsce, które ma prawo iterować po liniach: scheduler zna plan slotów, a kompozytor
/// pojedynczą linię, więc pętla po 312 liniach i po 63 cyklach musi mieszkać między nimi. Dzięki temu
/// wołający nie musi odtwarzać planowania phi1 ani wiedzieć, kiedy złożyć linię.
/// Cache’owany jest cały raster klatki, bo bufory matrix i Color RAM są wspólne dla ośmiu linii
/// jednego wiersza znaków: artykuł opisuje, że video matrix jest czytana raz, a potem odczytywana
/// z wewnętrznego bufora przy każdym g-accessie.
/// </remarks>
public static class C64VicIIFrameRenderer
{
    /// <summary>Szerokość okna obrazu w pikselach, czyli stały odcinek wyjścia sekwencera.</summary>
    public const int WindowWidth = 320;

    /// <summary>Szerokość widocznego obszaru z ramką: okno 320 pikseli i po 32 piksele ramki z każdej strony.</summary>
    public const int VisibleWidth = 384;

    /// <summary>Wysokość widocznego obszaru z ramką: linie rastra <see cref="VisibleFirstLine"/>–287.</summary>
    public const int VisibleHeight = 272;

    /// <summary>Pierwsza linia rastra widocznego obszaru; wcześniejsze linie są w pionowym wygaszaniu.</summary>
    public const int VisibleFirstLine = 16;

    /// <summary>Wysokość okna obrazu przy <c>RSEL=1</c>.</summary>
    public const int WindowHeight25Rows = 200;

    /// <summary>Wysokość okna obrazu przy <c>RSEL=0</c>.</summary>
    public const int WindowHeight24Rows = 192;

    /// <summary>Renderuje klatkę, uruchamiając zadany profil linia po linii.</summary>
    /// <param name="scheduler">Scheduler rastra podłączony do pamięci i rejestru rejestrów.</param>
    /// <param name="registers">Rejestr rejestrów dostarczający kolory, tryb i bity progu borderu.</param>
    /// <param name="geometry">Geometria licznika X, wybierająca granice okna.</param>
    /// <param name="warmupFrames">
    /// Liczba przebiegów rastra przed zapisaniem wyniku. Domyślnie pierwsza klatka jest odrzucana jako
    /// margines: stan pionowego przerzutnika borderu pochodzi z porównania dolnego **poprzedniej**
    /// klatki, więc przebieg startujący w środku klatki albo z wyłączonym DEN mógłby pokazać border
    /// jako okno obrazu. Przy ustawieniach rejestrów, których używa host tego modelu (DEN włączone,
    /// start od linii 0), przerzutniki są zerowane przez <see cref="C64VicIIBorderUnit.Reset"/>, a
    /// porównanie górne wypada przed oknem obrazu w tym samym przebiegu, więc rozbieg nie zmienia
    /// wycinka. Pokrywa to `ExtraWarmupFramesProduceTheSameSettledFrame` w `VicScreenshotTests`.
    /// </param>
    /// <returns>Klatkę złożoną z ostatniej przepuszczonej klatki rastra.</returns>
    /// <exception cref="ArgumentNullException">Argument ma wartość <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Liczba klatek rozbiegu jest ujemna.</exception>
    /// <remarks>
    /// Linie, w których sekwencer jest w idle state, renderują się jako tło: adres odczytu w idle
    /// (<c>$3FFF</c>/<c>$39FF</c>) i wyzerowane dane matrix to osobna ścieżka, której ten model nie
    /// prowadzi. Dla okna obrazu nie ma to znaczenia, bo warunek badline trzyma je w display state.
    /// </remarks>
    public static C64VicIIFrame Render(
        C64VicIIPalRasterScheduler scheduler,
        C64VicIIRegisters registers,
        C64VicIIBorderGeometry geometry,
        int warmupFrames = 1)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(registers);
        if (warmupFrames < 0)
            throw new ArgumentOutOfRangeException(nameof(warmupFrames), warmupFrames, "Warm-up frames cannot be negative.");

        var compositor = new C64VicIIRasterFrameComposer(scheduler, registers, geometry);
        C64VicIIFrame? frame = null;
        for (var pass = 0; pass <= warmupFrames; pass++)
        {
            compositor.BeginFrame();
            for (var rasterLine = 0; rasterLine < scheduler.Profile.LinesPerFrame; rasterLine++)
            {
                for (var cycle = 1; cycle <= scheduler.Profile.CyclesPerLine; cycle++)
                {
                    scheduler.Tick();
                    if (cycle == C64VicIIRasterFrameComposer.LineStateCaptureCycle)
                        compositor.CaptureLineState(rasterLine);
                }

                compositor.ComposeLine(rasterLine);
            }

            frame = compositor.CompleteFrame();
        }

        return frame!;
    }
}
