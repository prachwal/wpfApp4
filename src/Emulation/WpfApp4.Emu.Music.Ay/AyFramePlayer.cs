using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Ay;

/// <summary>
/// Źródło klatek rejestrów AY: strumień zapisany w pliku (YM, PSG, VTX) albo moduł trackera, który co klatkę wylicza rejestry.
/// Klatki są sekwencyjne; zapętlenie obsługuje samo źródło (po ostatniej klatce wraca na pętlę), a <see cref="NextFrame"/> zwraca false dopiero na prawdziwym końcu.
/// </summary>
public interface IAyFrameSource
{
    /// <summary>Częstotliwość klatek, Hz (zwykle 50, czasem 60 lub z nagłówka pliku).</summary>
    double FrameRateHz { get; }

    /// <summary>Zegar układu AY w Hz (ZX Spectrum 1 773 400, Atari ST 2 000 000, Amstrad CPC 1 000 000…).</summary>
    int ClockHz { get; }

    /// <summary>Wypełnia <paramref name="registers"/> (14 bajtów R0…R13) wartościami następnej klatki. R13 = 0xFF oznacza „nie zapisuj kształtu obwiedni” (zapis restartuje obwiednię).</summary>
    bool NextFrame(Span<byte> registers);

    /// <summary>Wraca na początek utworu.</summary>
    void Restart();
}

/// <summary>
/// Opcjonalne rozszerzenie <see cref="IAyFrameSource"/>: efekty zmieniające rejestry w trakcie klatki
/// (YM5/YM6: SID-voice, Digidrum, Sync-buzzer — przerwania timera MFP Atari ST).
/// </summary>
public interface IAyMidFrameEffects
{
    /// <summary>
    /// Wywoływane tuż po zapisaniu rejestrów klatki (<paramref name="cycles"/> = 0) i przed każdą próbką wyjścia;
    /// <paramref name="cycles"/> to liczba taktów zegara AY, które zaraz upłyną. Może zapisywać rejestry układu.
    /// </summary>
    void Advance(Ay38910 ay, long cycles);
}

/// <summary>
/// Odtwarzacz AY/YM sterowany klatkami rejestrów: co klatkę zapisuje rejestry do <see cref="Ay38910"/> i emuluje układ próbka po próbce
/// (44,1 kHz), dzięki czemu poza miksem dostępne są osobno kanały A, B i C (do wykresów). Wspólna baza dla YM, PSG, VTX, .ay i trackerów.
/// </summary>
public sealed class AyFramePlayer : IMusicPlayer
{
    private const int OutputRate = 44_100;
    private readonly IAyFrameSource _source;
    private readonly AyVariant _variant;
    private readonly IAyMidFrameEffects? _effects;
    private readonly byte[] _frame = new byte[14];
    private Ay38910 _ay;
    private double _samplesUntilFrame;
    private double _cyclesRemainder;
    private long _frames;
    private bool _ended;
    // Blokada składowej stałej: wyjście AY jest jednobiegunowe, a wykres i głośnik potrzebują sygnału wokół zera.
    private readonly double[] _previousInput = new double[4];
    private readonly double[] _previousOutput = new double[4];

    public AyFramePlayer(MusicInfo info, IAyFrameSource source, AyVariant variant = AyVariant.Ay38910)
    {
        Info = info ?? throw new ArgumentNullException(nameof(info));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _variant = variant;
        _effects = source as IAyMidFrameEffects;
        _ay = new Ay38910(source.ClockHz, variant);
        Restart();
    }

    public MusicInfo Info { get; }

    public int SampleRate => OutputRate;

    public IReadOnlyList<string> VoiceNames { get; } = ["Kanał A", "Kanał B", "Kanał C"];

    public int CurrentSong => 1;

    public TimeSpan Position => TimeSpan.FromSeconds(_frames / _source.FrameRateHz);

    public bool Ended => _ended;

    public void SelectSong(int song)
    {
        if (song != 1) throw new ArgumentOutOfRangeException(nameof(song), "Ten format ma jeden utwór.");
        Restart();
    }

    public void Restart()
    {
        _source.Restart();
        _ay = new Ay38910(_source.ClockHz, _variant);
        _samplesUntilFrame = 0;
        _cyclesRemainder = 0;
        _frames = 0;
        _ended = false;
        Array.Clear(_previousInput);
        Array.Clear(_previousOutput);
    }

    public void Render(short[] master, short[][]? voices, int count)
    {
        ArgumentNullException.ThrowIfNull(master);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, master.Length);
        var cyclesPerSample = (double)_source.ClockHz / OutputRate;
        var samplesPerFrame = OutputRate / _source.FrameRateHz;
        for (var i = 0; i < count; i++)
        {
            if (_ended)
            {
                master[i] = 0;
                if (voices is not null) for (var v = 0; v < voices.Length && v < 3; v++) voices[v][i] = 0;
                continue;
            }

            if (_samplesUntilFrame <= 0)
            {
                ApplyNextFrame();
                _samplesUntilFrame += samplesPerFrame;
                if (_ended) { i--; continue; }
            }

            _samplesUntilFrame--;
            _cyclesRemainder += cyclesPerSample;
            var cycles = (long)_cyclesRemainder;
            _cyclesRemainder -= cycles;
            _effects?.Advance(_ay, cycles);
            _ay.Advance(cycles);

            var a = _ay.ChannelOutput(0);
            var b = _ay.ChannelOutput(1);
            var c = _ay.ChannelOutput(2);
            master[i] = ToPcm(DcBlock(3, (a + b + c) / 3.0));
            if (voices is not null)
            {
                if (voices.Length > 0) voices[0][i] = ToPcm(DcBlock(0, a));
                if (voices.Length > 1) voices[1][i] = ToPcm(DcBlock(1, b));
                if (voices.Length > 2) voices[2][i] = ToPcm(DcBlock(2, c));
            }
        }
    }

    public IReadOnlyList<(string Name, byte Value)> ReadRegisters()
    {
        var registers = new (string, byte)[16];
        for (var i = 0; i < 16; i++) registers[i] = ($"R{i:X2}", _ay.ReadRegister(i));
        return registers;
    }

    public void Dispose() { }

    private void ApplyNextFrame()
    {
        _frame[13] = 0xFF;
        if (!_source.NextFrame(_frame)) { _ended = true; return; }
        for (var register = 0; register < 13; register++) _ay.WriteRegister(register, _frame[register]);
        if (_frame[13] != 0xFF) _ay.WriteRegister(13, _frame[13]);
        _effects?.Advance(_ay, 0);
        _frames++;
    }

    private double DcBlock(int channel, double input)
    {
        var output = input - _previousInput[channel] + 0.995 * _previousOutput[channel];
        _previousInput[channel] = input;
        _previousOutput[channel] = output;
        return output;
    }

    private static short ToPcm(double value) => (short)Math.Clamp((int)Math.Round(value), short.MinValue, short.MaxValue);
}
