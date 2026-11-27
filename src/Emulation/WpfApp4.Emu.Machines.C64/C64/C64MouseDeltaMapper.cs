namespace WpfApp4.Emu.Machines.C64;

/// <summary>
/// Zamienia ruch wskaźnika hosta (w jednostkach WPF) na całkowite kroki liczników myszy 1351: dzieli przez rozmiar piksela obrazu
/// osobno dla X i Y, a resztę ułamkową przenosi do następnego ruchu, żeby powolny ruch nie zanikał ani nie dryfował.
/// </summary>
public sealed class C64MouseDeltaMapper
{
    private double _remainderX;
    private double _remainderY;

    /// <param name="hostDeltaX">Ruch hosta w poziomie (DIP).</param>
    /// <param name="hostDeltaY">Ruch hosta w pionie (DIP).</param>
    /// <param name="dipPerPixelX">Ile DIP zajmuje jeden piksel obrazu C64 w poziomie (1, gdy skala nieznana).</param>
    /// <param name="dipPerPixelY">Ile DIP zajmuje jeden piksel obrazu C64 w pionie.</param>
    /// <returns>Całkowite kroki do podania modelowi myszy; (0, 0), gdy ruch jest jeszcze za mały.</returns>
    public (int X, int Y) Map(double hostDeltaX, double hostDeltaY, double dipPerPixelX = 1, double dipPerPixelY = 1)
    {
        if (dipPerPixelX <= 0 || dipPerPixelY <= 0) throw new ArgumentOutOfRangeException(nameof(dipPerPixelX), "Skala musi być dodatnia.");
        return Add(hostDeltaX / dipPerPixelX, hostDeltaY / dipPerPixelY);
    }

    /// <summary>Dodaje ruch podany już w pikselach obrazu (jak <see cref="Map"/> z skalą 1).</summary>
    public (int X, int Y) Add(double pixelsX, double pixelsY)
    {
        _remainderX += pixelsX;
        _remainderY += pixelsY;
        var x = (int)_remainderX;
        var y = (int)_remainderY;
        _remainderX -= x;
        _remainderY -= y;
        return (x, y);
    }

    public void Reset() => _remainderX = _remainderY = 0;
}
