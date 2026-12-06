using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Music.AdLib;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>Transfer jednego bajtu z lub do kanału 1 DMA (odczyt: pamięć → DSP, zapis: DSP → pamięć). Zwraca false, gdy kanał jest zamaskowany albo po TC.</summary>
public interface ISoundBlasterDma
{
    bool ReadByte(out byte value, out bool terminalCount);

    bool WriteByte(byte value, out bool terminalCount)
    {
        terminalCount = false;
        return false;
    }
}

/// <summary>
/// Sound Blaster 2.0 (DSP 2.01) = AdLib (OPL2 pod 388h/389h i 228h/229h, odziedziczony) + DSP/DAC/ADC: port bazowy 220h, DMA kanał 1, IRQ 7 (wszystko konfigurowalne).
/// Odtwarza i nagrywa próbki 8-bit mono przez DMA (single-cycle i auto-init, także direct ADC 20h) w tempie z komendy 40h. Próbki DAC trafiają do bufora 44 100 Hz; próbki ADC pochodzą z bufora wejściowego 44 100 Hz.
/// Pomijam: ADPCM, tryb 16-bit, mikser SB Pro, głośnik (komenda zapisuje tylko stan).
/// </summary>
public sealed class SoundBlaster : AdLibOpl2
{
    public const int DefaultBasePort = 0x220;
    /// <summary>Port bazowy domyślnej karty (zachowany dla kodu, który zna tylko standardowy adres).</summary>
    public const int BasePort = DefaultBasePort;
    public new const int OutputSampleRate = 44_100;
    private const int BufferedSamples = 16_384;
    private const int DefaultRate = 11_025;
    // Zapis do DSP jest ignorowany przez krótką chwilę po poprzednim (flaga zajętości 22Ch bit 7); sterowniki muszą czekać.
    private const int BusyMicroseconds = 10;

    private readonly PcmRing _pcm = new(OutputSampleRate, BufferedSamples);
    private readonly PcmRing _inputPcm = new(OutputSampleRate, BufferedSamples);
    private readonly Queue<byte> _output = new();
    private readonly List<byte> _params = [];
    private readonly int _basePort;
    private readonly long _busyCyclesWindow;
    private readonly ISoundBlasterDma _dma;
    private readonly Action _raiseIrq;
    private readonly long _clockHz;

    public SoundBlaster(int basePort, long clockHz, ISoundBlasterDma dma, Action raiseIrq) : base(clockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _basePort = basePort;
        _busyCyclesWindow = clockHz * BusyMicroseconds / 1_000_000;
        _dma = dma ?? throw new ArgumentNullException(nameof(dma));
        _raiseIrq = raiseIrq ?? throw new ArgumentNullException(nameof(raiseIrq));
        _clockHz = clockHz;
        UpdateRateFilter();
    }

    public SoundBlaster(long clockHz, ISoundBlasterDma dma, Action raiseIrq) : this(DefaultBasePort, clockHz, dma, raiseIrq) { }

    /// <summary>Port bazowy karty dla tego egzemplarza (220h albo 240h).</summary>
    public int Port => _basePort;

    /// <summary>DSP dekoduje 16 portów od bazy, a układ FM dodatkowo 388h/389h oraz 228h/229h (baza + 8/9).</summary>
    public override IReadOnlyList<PortRange> Ports =>
    [
        new((ushort)_basePort, (ushort)(_basePort + 15)),
        new(0x388, 0x389),
        new((ushort)(_basePort + 8), (ushort)(_basePort + 9))
    ];

    private int _rate = DefaultRate;
    private double _step, _alpha;
    private int _command = -1;           // komenda czekająca na bajty parametrów (-1 = brak)
    private int _paramsNeeded;
    private bool _resetLatched;
    private long _busyCycles;
    private bool _dmaActive, _paused, _autoInit, _speakerOn, _irqPending;
    private volatile bool _dmaRecording;
    private bool _outputMuted;           // D3h wycisza wyjście audio (DAC i DMA); D1h zdejmuje wyciszenie
    private int _blockLength = 1, _autoBlockLength = 1, _blockRemaining;
    private int _silenceRemaining;
    private double _prevValue, _lowPass; // interpolacja i filtr wyjścia
    private short _hold;                 // ostatnia wartość DAC (utrzymywana między próbkami)
    private double _inputPhase;          // faza resamplingu 44 100 Hz -> _rate Hz podczas nagrywania ADC
    private short _lastInputSample;
    private long _dspRemainder;          // reszta cykli zegara bazowego na próbkę DSP
    private long _dspIndex;              // numer kolejnej próbki DSP
    private double _outputPos;           // pozycja kolejnej próbki wyjściowej w próbkach DSP
    private short[] _mixScratch = [];

    public override string Name => "Sound Blaster 2.0";

    /// <summary>Liczba zakończonych bloków (IRQ 7 od DSP) od startu lub resetu.</summary>
    public long Blocks { get; private set; }

    /// <summary>Ile próbek DSP DMA nie dostarczyło, gdy odtwarzanie było aktywne (kanał zamaskowany lub po TC).</summary>
    public long Underruns { get; private set; }

    /// <summary>Zapisy do DSP odrzucone, bo DSP był zajęty.</summary>
    public long DroppedWrites { get; private set; }

    /// <summary>Tempo próbkowania DSP w Hz (z komendy 40h, ograniczone do 44 100).</summary>
    public int Rate => _rate;
    public bool DmaActive => _dmaActive;
    public bool IrqPending => _irqPending;
    public string State => _dmaActive ? (_paused ? "paused" : "dma") : _silenceRemaining > 0 ? "silence" : "idle";

    /// <summary>Diagnostyka bufora DSP/DAC (nadpisane / brakujące próbki, zapełnienie); bufor FM: <see cref="FmAudioStats"/>.</summary>
    public override (long Dropped, long Missing, int Buffered) AudioStats => _pcm.Stats;

    /// <summary>Diagnostyka bufora układu FM (OPL2) karty.</summary>
    public (long Dropped, long Missing, int Buffered) FmAudioStats => base.AudioStats;

    public override void Out(ushort port, byte value)
    {
        if (port is 0x388 or 0x389) { base.Out(port, value); return; }
        if (port == _basePort + 8 || port == _basePort + 9) { base.Out((ushort)(port - (_basePort + 8) + 0x388), value); return; } // FM karty SB 2.0 widoczny też pod bazą + 8/9
        switch (port - _basePort)
        {
            case 0x6:
                // Reset: zapis 1, potem 0.
                if ((value & 1) != 0) _resetLatched = true;
                else if (_resetLatched) { _resetLatched = false; ResetDsp(); }
                break;
            case 0xC:
                WriteDsp(value);
                break;
        }
    }

    public override byte In(ushort port)
    {
        if (port == 0x388 || port == _basePort + 8) return base.In(0x388);
        return (port - _basePort) switch
        {
            0xA => _output.Count > 0 ? _output.Dequeue() : (byte)0xFF,
            0xC => _busyCycles > 0 ? (byte)0x80 : (byte)0x00,
            0xE => AcknowledgeIrq(),
            _ => (byte)0xFF,
        };
    }

    private byte AcknowledgeIrq()
    {
        _irqPending = false;
        return (byte)(_output.Count > 0 ? 0x80 : 0x00);
    }

    private void WriteDsp(byte value)
    {
        if (_busyCycles > 0) { DroppedWrites++; return; }
        _busyCycles = _busyCyclesWindow;
        if (_command < 0)
        {
            _command = value;
            _params.Clear();
            _paramsNeeded = ParamCount(value);
            if (_paramsNeeded == 0) Execute();
            return;
        }
        _params.Add(value);
        if (_params.Count == _paramsNeeded) Execute();
    }

    /// <summary>Zapisuje próbki wejściowe PCM (44 100 Hz, 16-bit mono) do bufora nagrywania ADC.</summary>
    public void WriteInputSamples(ReadOnlySpan<short> samples)
    {
        _inputPcm.Write(samples);
        if (!samples.IsEmpty && !_dmaRecording)
        {
            _lastInputSample = samples[^1];
        }
    }

    private static int ParamCount(byte command) => command switch
    {
        0x10 or 0x40 or 0xE0 => 1,                      // DAC bezpośredni, stała czasowa, identyfikacja
        0x14 or 0x24 or 0x48 or 0x80 or 0x91 or 0x99 => 2, // DMA single-cycle (playback/recording), rozmiar bloku auto-init, cisza, high-speed single-cycle
        _ => 0,
    };

    private void Execute()
    {
        var command = (byte)_command;
        _command = -1;
        switch (command)
        {
            case 0x10: _hold = Sample(_params[0]); break;
            case 0x14: StartDma(Length(), autoInit: false, recording: false); break;
            case 0x1C: StartDma(_autoBlockLength, autoInit: true, recording: false); break;
            case 0x20: _output.Enqueue((byte)Math.Clamp((_lastInputSample >> 8) + 128, 0, 255)); break;
            case 0x24: StartDma(Length(), autoInit: false, recording: true); break;
            case 0x2C: StartDma(_autoBlockLength, autoInit: true, recording: true); break;
            case 0x91: StartDma(Length(), autoInit: false, recording: false); break; // high-speed: w tym modelu tak samo jak zwykłe DMA
            case 0x90: StartDma(_autoBlockLength, autoInit: true, recording: false); break;
            case 0x99: StartDma(Length(), autoInit: false, recording: true); break;
            case 0x98: StartDma(_autoBlockLength, autoInit: true, recording: true); break;
            case 0x40: _rate = (int)Math.Min(1_000_000 / (256 - _params[0]), OutputSampleRate); UpdateRateFilter(); break;
            case 0x48: _autoBlockLength = Length(); break;
            case 0x80: _silenceRemaining = Length(); break;
            case 0xD0: _paused = true; break;
            case 0xD4: _paused = false; break;
            case 0xD1: _speakerOn = true; _outputMuted = false; break;
            case 0xD3: _speakerOn = false; _outputMuted = true; break;
            case 0xD8: _output.Enqueue(_speakerOn ? (byte)0xFF : (byte)0x00); break;
            case 0xDA: _autoInit = false; break; // wyjście z auto-init po bieżącym bloku
            case 0xE0: _output.Enqueue((byte)~_params[0]); break;
            case 0xE1: _output.Enqueue(0x02); _output.Enqueue(0x01); break;
            case 0xF2: _irqPending = true; _raiseIrq(); break;
            default: break; // nieznane komendy są ignorowane (DSP nie zawiesza się)
        }
    }

    private int Length() => (_params[0] | _params[1] << 8) + 1;

    private void StartDma(int length, bool autoInit, bool recording)
    {
        _dmaActive = true;
        _autoInit = autoInit;
        _dmaRecording = recording;
        if (recording) _inputPhase = 0;
        _blockLength = length;
        _blockRemaining = length;
        _paused = false;
    }

    private void UpdateRateFilter()
    {
        _step = _rate / (double)OutputSampleRate;
        _alpha = 1 - Math.Exp(-2 * Math.PI * Math.Min(_rate * 0.4, OutputSampleRate * 0.45) / OutputSampleRate);
    }

    private static short Sample(byte value) => (short)((value - 128) << 8);

    /// <summary>Jedna próbka DSP: pobranie z DMA (odtwarzanie) albo zapis do DMA (nagrywanie), potem aktualizacja wyjścia.</summary>
    // perf-reviewed 2026-12-06: zero allocations in Tick for both DAC playback and ADC DMA recording.
    private void Tick()
    {
        var value = _hold;
        if (_silenceRemaining > 0)
        {
            value = 0;
            if (--_silenceRemaining == 0) BlockEnded(dmaEnded: false);
        }
        else if (_dmaActive && !_paused)
        {
            if (_dmaRecording)
            {
                _inputPhase += 1.0 / _step;
                var toRead = (int)_inputPhase;
                _inputPhase -= toRead;
                if (toRead > 0)
                {
                    Span<short> scratch = stackalloc short[64];
                    var anyRead = false;
                    var remaining = toRead;
                    while (remaining > 0)
                    {
                        var chunk = Math.Min(remaining, scratch.Length);
                        var read = _inputPcm.Read(scratch[..chunk]);
                        if (read > 0)
                        {
                            _lastInputSample = scratch[read - 1];
                            anyRead = true;
                        }
                        remaining -= chunk;
                    }
                    if (!anyRead)
                    {
                        _lastInputSample = 0;
                    }
                }

                var raw = (byte)Math.Clamp((_lastInputSample >> 8) + 128, 0, 255);
                if (_dma.WriteByte(raw, out _))
                {
                    if (--_blockRemaining == 0) BlockEnded(dmaEnded: true);
                }
                else Underruns++;

                value = 0;
            }
            else if (_dma.ReadByte(out var raw, out _))
            {
                value = _hold = Sample(raw);
                if (--_blockRemaining == 0) BlockEnded(dmaEnded: true);
            }
            else Underruns++;
        }

        _dspIndex++;
        if (_outputMuted) value = 0;   // cisza na wyjściu; DMA i IRQ działają dalej
        // Podwyższanie próbkowania (np. 11 kHz -> 44,1 kHz): interpolacja liniowa + filtr jednobiegunowy ~0,4 * rate.
        // Samo powtarzanie próbki (zero-order hold) daje silne obrazy widma (metaliczne "buczenie").
        while (_outputPos < _dspIndex)
        {
            var frac = 1 - (_dspIndex - _outputPos);
            var interpolated = _prevValue + (value - _prevValue) * frac;
            _lowPass += _alpha * (interpolated - _lowPass);
            _pcm.Write((short)Math.Clamp(Math.Round(_lowPass), short.MinValue, short.MaxValue));
            _outputPos += _step;
        }
        _prevValue = value;
    }

    private void BlockEnded(bool dmaEnded)
    {
        Blocks++;
        if (dmaEnded)
        {
            if (_autoInit) _blockRemaining = _blockLength;
            else
            {
                _dmaActive = false;
                _dmaRecording = false;
            }
        }
        _irqPending = true;
        _raiseIrq();
    }

    public override void Advance(long cycles)
    {
        base.Advance(cycles);
        _busyCycles = Math.Max(0, _busyCycles - cycles);
        _dspRemainder += cycles * _rate;
        var ticks = _dspRemainder / _clockHz;
        _dspRemainder %= _clockHz;
        for (var tick = 0L; tick < ticks; tick++) Tick();
    }

    /// <summary>Próbki karty: FM (OPL2) zmiksowany z DSP/DAC (sumowanie z ograniczeniem).</summary>
    public override int ReadSamples(Span<short> destination)
    {
        base.ReadSamples(destination);
        return MixInto(destination); // liczba próbek z DSP (jak przed wprowadzeniem FM)
    }

    /// <summary>Dodaje próbki DSP/DAC do <paramref name="destination"/> (sumowanie z ograniczeniem).</summary>
    public int MixInto(Span<short> destination)
    {
        if (_mixScratch.Length < destination.Length) _mixScratch = new short[destination.Length];
        var scratch = _mixScratch.AsSpan(0, destination.Length);
        var count = _pcm.Read(scratch);
        scratch[count..].Clear(); // cisza zamiast powtórzenia: brak próbek to brak dźwięku z DSP
        for (var i = 0; i < destination.Length; i++)
            destination[i] = (short)Math.Clamp(destination[i] + scratch[i], short.MinValue, short.MaxValue);
        return count;
    }

    private void ResetDsp()
    {
        _output.Clear();
        _params.Clear();
        _command = -1;
        _paramsNeeded = 0;
        _dmaActive = _paused = _autoInit = _dmaRecording = _speakerOn = _outputMuted = false;
        _silenceRemaining = 0;
        _blockLength = _blockRemaining = 1;
        _rate = DefaultRate;
        UpdateRateFilter();
        _hold = 0;
        _inputPhase = 0;
        _lastInputSample = 0;
        _inputPcm.Clear();
        _busyCycles = 0;
        _output.Enqueue(0xAA);
    }

    public override void Reset()
    {
        base.Reset();
        ResetDsp();
        _output.Clear();
        _resetLatched = _irqPending = false;
        _autoBlockLength = 1;
        Blocks = Underruns = DroppedWrites = 0;
        _dspRemainder = _dspIndex = 0;
        _outputPos = 0;
        _prevValue = _lowPass = 0;
        _pcm.Clear();
    }
}
