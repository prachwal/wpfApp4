using System.Text;
using WpfApp4.Emu.Music.Ay;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Trackers;

/// <summary>
/// Wspólna baza odtwarzaczy modułów trackerów ZX Spectrum: odczyt modułu z kontrolą zakresów (każdy wskaźnik sprawdzany względem długości pliku),
/// zapętlenie, „suchy bieg” do wyznaczenia długości utworu i składanie 14 rejestrów AY.
/// Utwory trackerów nie mają końca — po ostatniej pozycji wracają na pozycję pętli, więc <see cref="NextFrame"/> zwraca false tylko po błędzie danych.
/// </summary>
public abstract class TrackerFrameSourceBase : IAyFrameSource
{
    /// <summary>Zegar AY w ZX Spectrum 128.</summary>
    public const int ZxSpectrumClockHz = 1_773_400;

    /// <summary>Limit „suchego biegu”: 30 minut przy 50 Hz.</summary>
    public const int MaxMeasuredFrames = 30 * 60 * 50;

    private readonly byte[] _module;
    private bool _failed;

    private protected TrackerFrameSourceBase(byte[] module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _module = module;
    }

    public double FrameRateHz => 50;

    public int ClockHz => ZxSpectrumClockHz;

    /// <summary>Ile razy utwór wrócił na pozycję pętli od ostatniego <see cref="Restart"/>.</summary>
    public int LoopCount { get; private set; }

    public bool NextFrame(Span<byte> registers)
    {
        if (_failed) return false;
        try
        {
            PlayFrame(registers);
            return true;
        }
        catch (MusicFormatException)
        {
            // Uszkodzony fragment, którego suchy bieg nie odwiedził: kończymy utwór zamiast wywracać odtwarzanie.
            _failed = true;
            return false;
        }
    }

    public void Restart()
    {
        _failed = false;
        LoopCount = 0;
        Reset();
    }

    /// <summary>
    /// Odtwarza utwór „na sucho” do pierwszego powrotu na pozycję pętli (limit <see cref="MaxMeasuredFrames"/>) i wraca na początek.
    /// Przy okazji przechodzi przez wszystkie wzorce, więc uszkodzone dane wychodzą tu jako <see cref="MusicFormatException"/>.
    /// </summary>
    /// <returns>Czas do pętli albo null, gdy utwór nie zapętlił się w limicie.</returns>
    public TimeSpan? MeasureDuration()
    {
        Restart();
        Span<byte> registers = stackalloc byte[14];
        TimeSpan? duration = null;
        for (var frame = 0; frame < MaxMeasuredFrames; frame++)
        {
            PlayFrame(registers);
            if (LoopCount > 0)
            {
                duration = TimeSpan.FromSeconds(frame / FrameRateHz);
                break;
            }
        }

        Restart();
        return duration;
    }

    /// <summary>Ustawia stan na początek utworu.</summary>
    protected abstract void Reset();

    /// <summary>Wylicza rejestry następnej klatki. Może rzucić <see cref="MusicFormatException"/> przy wskaźniku poza plikiem.</summary>
    protected abstract void PlayFrame(Span<byte> registers);

    /// <summary>Zgłasza powrót na pozycję pętli.</summary>
    protected void OnLooped() => LoopCount++;

    protected int ModuleLength => _module.Length;

    /// <summary>Bajt modułu; poza plikiem → <see cref="MusicFormatException"/>.</summary>
    protected byte Byte(int offset) =>
        (uint)offset < (uint)_module.Length ? _module[offset] : throw new MusicFormatException($"Uszkodzony moduł: odwołanie do bajtu {offset} poza plikiem ({_module.Length} B).");

    /// <summary>Słowo 16-bitowe little-endian.</summary>
    protected int Word(int offset) => Byte(offset) | Byte(offset + 1) << 8;

    /// <summary>Tekst ASCII z nagłówka (znaki sterujące → spacje, bez spacji na końcu).</summary>
    protected string Text(int offset, int length)
    {
        var builder = new StringBuilder(length);
        for (var i = 0; i < length && offset + i < _module.Length; i++)
        {
            var value = _module[offset + i];
            builder.Append(value is >= 0x20 and < 0x7F ? (char)value : ' ');
        }

        return builder.ToString().Trim();
    }

    /// <summary>Składa 14 rejestrów AY. Okresy tonu są obcinane do 12 bitów; <paramref name="envelopeShape"/> &lt; 0 = bez zapisu R13.</summary>
    protected static void WriteRegisters(
        Span<byte> registers, int toneA, int toneB, int toneC, int noise, int mixer, int amplitudeA, int amplitudeB, int amplitudeC, int envelopePeriod, int envelopeShape)
    {
        registers[0] = (byte)toneA;
        registers[1] = (byte)(toneA >> 8 & 0x0F);
        registers[2] = (byte)toneB;
        registers[3] = (byte)(toneB >> 8 & 0x0F);
        registers[4] = (byte)toneC;
        registers[5] = (byte)(toneC >> 8 & 0x0F);
        registers[6] = (byte)(noise & 0x1F);
        registers[7] = (byte)(mixer & 0x3F);
        registers[8] = (byte)(amplitudeA & 0x1F);
        registers[9] = (byte)(amplitudeB & 0x1F);
        registers[10] = (byte)(amplitudeC & 0x1F);
        registers[11] = (byte)envelopePeriod;
        registers[12] = (byte)(envelopePeriod >> 8);
        registers[13] = envelopeShape < 0 ? (byte)0xFF : (byte)(envelopeShape & 0x0F);
    }

    /// <summary>Wspólna ścieżka <see cref="IMusicFormat.Load"/>: suchy bieg (walidacja + czas) i odtwarzacz.</summary>
    internal static AyFramePlayer CreatePlayer(TrackerFrameSourceBase source, string title, string author, string format, string details)
    {
        var duration = source.MeasureDuration();
        var info = new MusicInfo(title, author, "", format, MusicChip.Ay, 1, 1, duration, Details: details);
        return new AyFramePlayer(info, source);
    }
}
