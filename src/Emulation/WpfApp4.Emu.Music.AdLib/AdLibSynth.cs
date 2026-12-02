using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Music.AdLib;

/// <summary>Parametry jednego operatora OPL2 (rejestry 20h/40h/60h/80h/E0h).</summary>
public sealed record AdLibOperator(int Multiplier, int Ksl, int TotalLevel, int Attack, int Decay, int SustainLevel, int Release, int Waveform, bool Tremolo, bool Vibrato, bool Sustained, bool Ksr);

/// <summary>Brzmienie dwuoperatorowe: modulator + nośna, sprzężenie zwrotne i łączenie (FM albo addytywne).</summary>
public sealed record AdLibPatch(AdLibOperator Modulator, AdLibOperator Carrier, int Feedback, bool Additive);

/// <summary>
/// Syntezator na rdzeniu <see cref="AdLibOpl2"/> bez komputera PC: 9 głosów, alokacja nut, programowanie rejestrów z <see cref="AdLibPatch"/>.
/// Jako <see cref="IAudioStreamSource"/> sam „napędza” układ: każde pobranie próbek przesuwa zegar chipa o odpowiednią liczbę cykli.
/// </summary>
public sealed class AdLibSynth : IAudioStreamSource
{
    private const long Clock = 4_772_727;
    public const int Voices = 9;
    private static readonly int[] ModulatorOffset = [0x00, 0x01, 0x02, 0x08, 0x09, 0x0A, 0x10, 0x11, 0x12];

    private readonly object _gate = new();
    private readonly AdLibOpl2 _opl = new(Clock);
    private readonly int[] _note = new int[Voices];
    private readonly long[] _age = new long[Voices];
    private readonly int[] _fnumBlock = new int[Voices];
    private long _clock;
    private long _cycleRemainder;
    private double _volume = 1;

    public AdLibSynth(AdLibPatch? patch = null)
    {
        Array.Fill(_note, -1);
        Write(0x01, 0x20);
        SetPatch(patch ?? Presets[0].Patch);
    }

    public int SampleRate => AdLibOpl2.OutputSampleRate;

    /// <summary>Głośność wyjścia 0–2 (1 = bez zmian).</summary>
    public double Volume { get => _volume; set => _volume = Math.Clamp(value, 0, 2); }

    public static IReadOnlyList<(string Name, AdLibPatch Patch)> Presets { get; } =
    [
        ("Organy", new(new(1, 0, 24, 15, 0, 0, 7, 0, false, true, true, false), new(1, 0, 0, 15, 0, 0, 7, 0, false, false, true, false), 0, false)),
        ("Dzwon FM", new(new(7, 0, 22, 15, 4, 8, 6, 0, false, false, false, false), new(1, 0, 0, 15, 4, 8, 6, 0, false, false, false, false), 4, false)),
        ("Bas", new(new(1, 0, 20, 15, 7, 4, 7, 0, false, false, false, false), new(1, 0, 0, 15, 6, 4, 8, 0, false, false, false, false), 5, false)),
        ("Szarpany", new(new(2, 0, 28, 15, 8, 6, 8, 0, false, false, false, true), new(1, 0, 4, 15, 6, 8, 8, 0, false, false, false, true), 2, false)),
        ("Flet", new(new(1, 0, 40, 11, 0, 0, 6, 0, false, true, true, false), new(1, 0, 0, 10, 0, 0, 6, 0, true, true, true, false), 0, false)),
        ("Sinus", new(new(1, 0, 63, 15, 0, 0, 7, 0, false, false, true, false), new(1, 0, 0, 15, 0, 0, 7, 0, false, false, true, false), 0, true)),
    ];

    private void Write(int register, int value)
    {
        _opl.Out(0x388, (byte)register);
        _opl.Out(0x389, (byte)value);
    }

    private void WriteOperator(int offset, AdLibOperator op)
    {
        Write(0x20 + offset, (op.Tremolo ? 0x80 : 0) | (op.Vibrato ? 0x40 : 0) | (op.Sustained ? 0x20 : 0) | (op.Ksr ? 0x10 : 0) | (op.Multiplier & 15));
        Write(0x40 + offset, ((op.Ksl & 3) << 6) | (op.TotalLevel & 63));
        Write(0x60 + offset, ((op.Attack & 15) << 4) | (op.Decay & 15));
        Write(0x80 + offset, ((op.SustainLevel & 15) << 4) | (op.Release & 15));
        Write(0xE0 + offset, op.Waveform & 3);
    }

    /// <summary>Programuje brzmienie we wszystkich dziewięciu głosach (grające nuty zmieniają barwę od razu).</summary>
    public void SetPatch(AdLibPatch patch)
    {
        lock (_gate)
        {
            for (var voice = 0; voice < Voices; voice++)
            {
                WriteOperator(ModulatorOffset[voice], patch.Modulator);
                WriteOperator(ModulatorOffset[voice] + 3, patch.Carrier);
                Write(0xC0 + voice, ((patch.Feedback & 7) << 1) | (patch.Additive ? 1 : 0));
            }
        }
    }

    /// <summary>Para (F-number, blok) dla nuty MIDI; blok dobrany tak, by F-number mieścił się w 10 bitach.</summary>
    public static (int Fnum, int Block) Frequency(int midiNote)
    {
        var hertz = 440 * Math.Pow(2, (midiNote - 69) / 12.0);
        for (var block = 0; block < 8; block++)
        {
            var fnum = (int)Math.Round(hertz * (1 << (20 - block)) / AdLibOpl2.ChipSampleRate);
            if (fnum <= 1023) return (fnum, block);
        }
        return (1023, 7);
    }

    public void NoteOn(int midiNote)
    {
        lock (_gate)
        {
            var voice = Array.IndexOf(_note, midiNote);
            if (voice < 0) voice = Array.IndexOf(_note, -1);
            if (voice < 0) voice = Array.IndexOf(_age, _age.Min());
            var (fnum, block) = Frequency(midiNote);
            _fnumBlock[voice] = block << 2 | fnum >> 8;
            Write(0xB0 + voice, _fnumBlock[voice]);   // zwolnij klawisz, żeby obwiednia wystartowała od nowa
            Write(0xA0 + voice, fnum & 0xFF);
            Write(0xB0 + voice, 0x20 | _fnumBlock[voice]);
            _note[voice] = midiNote;
            _age[voice] = ++_clock;
        }
    }

    public void NoteOff(int midiNote)
    {
        lock (_gate)
        {
            var voice = Array.IndexOf(_note, midiNote);
            if (voice < 0) return;
            Write(0xB0 + voice, _fnumBlock[voice]);
            _note[voice] = -1;
            _age[voice] = 0;
        }
    }

    /// <summary>Nuta MIDI grana przez głos (-1 = wolny). Tylko do podglądu; nie jest na ścieżce audio.</summary>
    public int VoiceNote(int voice)
    {
        lock (_gate) return _note[voice];
    }

    public void AllNotesOff()
    {
        for (var note = 0; note < 128; note++) NoteOff(note);
    }

    public int ReadSamples(Span<short> destination)
    {
        lock (_gate)
        {
            _cycleRemainder += destination.Length * Clock;
            var cycles = _cycleRemainder / SampleRate;
            _cycleRemainder %= SampleRate;
            _opl.Advance(cycles);
            var count = _opl.ReadSamples(destination);
            if (_volume != 1)
                for (var i = 0; i < destination.Length; i++) destination[i] = (short)Math.Clamp((int)(destination[i] * _volume), short.MinValue, short.MaxValue);
            return count;
        }
    }
}
