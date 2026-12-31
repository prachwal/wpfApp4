using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Music.AdLib;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>Źródło sygnału wejściowego dla przetwornika ADC karty Sound Blaster.</summary>
public enum SoundBlasterInputSource
{
    HostInput = 0,
    OutputLoopback = 1,
    Combined = 2
}

public sealed record SoundBlasterState(
    AdLibOpl2State Opl2, int BasePort, long ClockHz, int InputSampleRate, int Rate,
    int Command, int ParamsNeeded, byte[] Parameters, byte[] OutputQueue, bool ResetLatched, long BusyCycles,
    bool DmaActive, bool Paused, bool AutoInit, bool SpeakerOn, bool IrqPending, bool DmaRecording, bool OutputMuted,
    int BlockLength, int AutoBlockLength, int BlockRemaining, int SilenceRemaining,
    double PreviousValue, double LowPass, short Hold, double InputPhase, double LoopbackPhase,
    short LastInputSample, short LastDacOutput, SoundBlasterInputSource InputSource, int LastLoopbackSample,
    long DspRemainder, long DspIndex, double OutputPosition, long Blocks, long Underruns, long DroppedWrites,
    short[]? InputPcm = null, short[]? LoopbackPcm = null, SoundBlasterTransferState? Transfer = null);

/// <summary>Transfer jednego bajtu z lub do kanału 1 DMA (odczyt: pamięć → DSP, zapis: DSP → pamięć). Zwraca false, gdy kanał jest zamaskowany albo po TC.</summary>
public interface ISoundBlasterDma
{
    bool ReadByte(out byte value, out bool terminalCount);

    bool WriteByte(byte value, out bool terminalCount)
    {
        terminalCount = false;
        return false;
    }

    bool ReadWord(out ushort value, out bool terminalCount)
    {
        value = 0;
        terminalCount = false;
        return false;
    }

    bool WriteWord(ushort value, out bool terminalCount)
    {
        terminalCount = false;
        return false;
    }
}

/// <summary>
/// Sound Blaster 2.0 lub 16: OPL2, DSP, DAC i ADC. PCM 8- i 16-bit (SB16), DMA single-cycle i auto-init
/// oraz odtwarzanie ADPCM. Stereo jest sumowane do mono. OPL3 i pełny mikser analogowy nie są emulowane.
/// </summary>
public sealed partial class SoundBlaster : AdLibOpl2
{
    public const int DefaultBasePort = 0x220;
    /// <summary>Port bazowy domyślnej karty (zachowany dla kodu, który zna tylko standardowy adres).</summary>
    public const int BasePort = DefaultBasePort;
    public new const int OutputSampleRate = 44_100;
    private const int BufferedSamples = 16_384;
    private const int DefaultRate = 11_025;
    private const int DefaultAutoBlockLength = 32_768; // DSP reset: 7FFFh + 1 bajt
    // Zapis do DSP jest ignorowany przez krótką chwilę po poprzednim (flaga zajętości 22Ch bit 7); sterowniki muszą czekać.
    private const int BusyMicroseconds = 10;

    private readonly PcmRing _pcm = new(OutputSampleRate, BufferedSamples);
    private readonly PcmRing _inputPcm = new(OutputSampleRate, BufferedSamples);
    private readonly PcmRing _loopbackPcm = new(OutputSampleRate, BufferedSamples);
    private readonly short[] _pcmScratch = new short[256];
    private readonly object _inputGate = new();
    private readonly Queue<byte> _output = new();
    private readonly List<byte> _params = [];
    private readonly int _basePort;
    private readonly long _busyCyclesWindow;
    private readonly ISoundBlasterDma _dma;
    private readonly Action _raiseIrq;
    private readonly long _clockHz;

    public SoundBlaster(int basePort, long clockHz, ISoundBlasterDma dma, Action raiseIrq,
        SoundBlasterModel model = SoundBlasterModel.Sb2, int irq = 7, int dma8 = 1, int dma16 = 5) : base(clockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _basePort = basePort;
        _busyCyclesWindow = clockHz * BusyMicroseconds / 1_000_000;
        _dma = dma ?? throw new ArgumentNullException(nameof(dma));
        _raiseIrq = raiseIrq ?? throw new ArgumentNullException(nameof(raiseIrq));
        _clockHz = clockHz;
        _model = model;
        _mixerIrq = irq;
        _mixerDma = (byte)((1 << dma8) | (1 << dma16));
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
    private volatile int _inputSampleRate = OutputSampleRate;
    private double _step, _alpha;
    private int _command = -1;           // komenda czekająca na bajty parametrów (-1 = brak)
    private int _paramsNeeded;
    private bool _resetLatched;
    private long _busyCycles;
    private bool _dmaActive, _paused, _autoInit, _speakerOn, _irqPending;
    private volatile bool _dmaRecording;
    private bool _outputMuted;           // D3h wycisza wyjście DAC; DMA działa dalej
    private int _blockLength = 1, _autoBlockLength = DefaultAutoBlockLength, _blockRemaining;
    private int _silenceRemaining;
    private double _prevValue, _lowPass; // interpolacja i filtr wyjścia
    private short _hold;                 // ostatnia wartość DAC (utrzymywana między próbkami)
    private double _inputPhase;          // faza resamplingu InputSampleRate -> _rate Hz podczas nagrywania ADC
    private double _loopbackPhase;       // faza resamplingu 44 100 Hz -> _rate Hz dla pętli zwrotnej wyjścia
    private short _lastInputSample;
    private short _lastDacOutput;
    private volatile int _inputSource;
    private volatile int _lastLoopbackSample;
    private long _dspRemainder;          // reszta cykli zegara bazowego na próbkę DSP
    private long _dspIndex;              // numer kolejnej próbki DSP
    private double _outputPos;           // pozycja kolejnej próbki wyjściowej w próbkach DSP
    private short[] _mixScratch = [];

    public override string Name => _model == SoundBlasterModel.Sb16 ? "Sound Blaster 16" : "Sound Blaster 2.0";

    /// <summary>Liczba zakończonych bloków (IRQ 7 od DSP) od startu lub resetu.</summary>
    public long Blocks { get; private set; }

    /// <summary>Ile próbek DSP DMA nie dostarczyło, gdy odtwarzanie było aktywne (kanał zamaskowany lub po TC).</summary>
    public long Underruns { get; private set; }

    /// <summary>Zapisy do DSP odrzucone, bo DSP był zajęty.</summary>
    public long DroppedWrites { get; private set; }
    public PcmRing DacPcm => _pcm;

    /// <summary>Tempo próbkowania DSP w Hz (z komendy 40h, ograniczone do 44 100).</summary>
    public int Rate => _rate;
    public bool DmaActive => _dmaActive;
    public bool IrqPending => _irqPending;
    public string State => _dmaActive ? (_paused ? "paused" : "dma") : _silenceRemaining > 0 ? "silence" : "idle";

    /// <summary>Częstotliwość próbkowania bufora wejściowego hosta w Hz (domyślnie 44 100).</summary>
    public int InputSampleRate
    {
        get => _inputSampleRate;
        set => _inputSampleRate = Math.Clamp(value, 8_000, 96_000);
    }

    public new SoundBlasterState CaptureState()
    {
        lock (_inputGate)
            return new SoundBlasterState(base.CaptureState(), _basePort, _clockHz, _inputSampleRate, _rate, _command, _paramsNeeded,
            _params.ToArray(), _output.ToArray(), _resetLatched, _busyCycles, _dmaActive, _paused, _autoInit, _speakerOn,
            _irqPending, _dmaRecording, _outputMuted, _blockLength, _autoBlockLength, _blockRemaining, _silenceRemaining,
            _prevValue, _lowPass, _hold, _inputPhase, _loopbackPhase, _lastInputSample, _lastDacOutput,
            (SoundBlasterInputSource)_inputSource, _lastLoopbackSample, _dspRemainder, _dspIndex, _outputPos,
            Blocks, Underruns, DroppedWrites, _inputPcm.CopyRecent(int.MaxValue), _loopbackPcm.CopyRecent(int.MaxValue), CaptureTransfer());
    }

    public static void ValidateState(SoundBlasterState state, int basePort, long clockHz)
    {
        if (state.BasePort != basePort || state.ClockHz != clockHz || state.InputSampleRate is < 8_000 or > 96_000
            || state.Rate is < 1 or > OutputSampleRate || state.Command is < -1 or > 255 || state.ParamsNeeded is < 0 or > 3
            || state.Parameters.Length > state.ParamsNeeded || (state.Command >= 0 && state.ParamsNeeded == 0)
            || state.OutputQueue.Length > 65_536 || state.BusyCycles < 0 || state.BusyCycles > clockHz * BusyMicroseconds / 1_000_000
            || (state.DmaRecording && !state.DmaActive) || state.InputPcm is { Length: > BufferedSamples } || state.LoopbackPcm is { Length: > BufferedSamples }
            || state.BlockLength < 1 || state.AutoBlockLength < 1 || state.BlockRemaining < 0 || state.BlockRemaining > state.BlockLength
            || state.SilenceRemaining < 0 || !double.IsFinite(state.PreviousValue) || !double.IsFinite(state.LowPass)
            || !double.IsFinite(state.InputPhase) || state.InputPhase is < 0 or >= 1 || !double.IsFinite(state.LoopbackPhase) || state.LoopbackPhase is < 0 or >= 1
            || state.InputSource is < SoundBlasterInputSource.HostInput or > SoundBlasterInputSource.Combined
            || state.LastLoopbackSample is < short.MinValue or > short.MaxValue || state.DspRemainder < 0 || state.DspRemainder >= clockHz
            // Następna pozycja resamplingu może wyprzedzać indeks DSP o mniej niż jedną próbkę.
            || state.DspIndex < 0 || !double.IsFinite(state.OutputPosition) || state.OutputPosition < 0 || state.OutputPosition > state.DspIndex + 1.0
            || state.Blocks < 0 || state.Underruns < 0 || state.DroppedWrites < 0)
            throw new InvalidDataException("Stan Sound Blaster ma inną konfigurację lub nieprawidłowy stan.");
        AdLibOpl2.ValidateState(state.Opl2, clockHz);
        ValidateTransfer(state.Transfer);
    }

    public void RestoreState(SoundBlasterState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state, _basePort, _clockHz);
        if ((state.Transfer?.Model ?? SoundBlasterModel.Sb2) != _model)
            throw new InvalidDataException("Stan pochodzi z innego modelu Sound Blaster.");
        lock (_inputGate)
        {
            base.RestoreState(state.Opl2);
            _inputSampleRate = state.InputSampleRate;
            _rate = state.Rate;
            UpdateRateFilter();
            _command = state.Command;
            _paramsNeeded = state.ParamsNeeded;
            _params.Clear();
            _params.AddRange(state.Parameters);
            _output.Clear();
            foreach (var value in state.OutputQueue) _output.Enqueue(value);
            _resetLatched = state.ResetLatched;
            _busyCycles = state.BusyCycles;
            _dmaActive = state.DmaActive;
            _paused = state.Paused;
            _autoInit = state.AutoInit;
            _speakerOn = state.SpeakerOn;
            _irqPending = state.IrqPending;
            RestoreTransfer(state.Transfer);
            _dmaRecording = state.DmaRecording;
            _outputMuted = state.OutputMuted;
            _blockLength = state.BlockLength;
            _autoBlockLength = state.AutoBlockLength;
            _blockRemaining = state.BlockRemaining;
            _silenceRemaining = state.SilenceRemaining;
            _prevValue = state.PreviousValue;
            _lowPass = state.LowPass;
            _hold = state.Hold;
            _inputPhase = state.InputPhase;
            _loopbackPhase = state.LoopbackPhase;
            _lastInputSample = state.LastInputSample;
            _lastDacOutput = state.LastDacOutput;
            _inputSource = (int)state.InputSource;
            _lastLoopbackSample = state.LastLoopbackSample;
            _dspRemainder = state.DspRemainder;
            _dspIndex = state.DspIndex;
            _outputPos = state.OutputPosition;
            Blocks = state.Blocks;
            Underruns = state.Underruns;
            DroppedWrites = state.DroppedWrites;
            _inputPcm.Clear();
            _loopbackPcm.Clear();
            if (state.InputPcm is not null) _inputPcm.Write(state.InputPcm);
            if (state.LoopbackPcm is not null) _loopbackPcm.Write(state.LoopbackPcm);
            _pcm.Clear();
        }
    }

    /// <summary>Źródło próbek dla nagrywania ADC (wejście hosta, pętla zwrotna wyjścia lub miks obu).</summary>
    public SoundBlasterInputSource InputSource
    {
        get => (SoundBlasterInputSource)_inputSource;
        set
        {
            lock (_inputGate)
            {
                if (_inputSource != (int)value)
                {
                    _inputSource = (int)value;
                    _loopbackPcm.Clear();
                    _lastLoopbackSample = 0;
                }
            }
        }
    }

    /// <summary>Diagnostyka bufora DSP/DAC (nadpisane / brakujące próbki, zapełnienie); bufor FM: <see cref="FmAudioStats"/>.</summary>
    public override (long Dropped, long Missing, int Buffered) AudioStats => _pcm.Stats;

    public override int AvailableSamples => Math.Min(base.AvailableSamples, _pcm.Stats.Buffered);

    /// <summary>Diagnostyka bufora układu FM (OPL2) karty.</summary>
    public (long Dropped, long Missing, int Buffered) FmAudioStats => base.AudioStats;

    public override void Out(ushort port, byte value)
    {
        if (port is 0x388 or 0x389) { base.Out(port, value); return; }
        if (port == _basePort + 8 || port == _basePort + 9) { base.Out((ushort)(port - (_basePort + 8) + 0x388), value); return; } // FM karty SB 2.0 widoczny też pod bazą + 8/9
        switch (port - _basePort)
        {
            case 0x4 when _model == SoundBlasterModel.Sb16: _mixerIndex = value; break;
            case 0x5 when _model == SoundBlasterModel.Sb16: break;
            case 0x6:
                // Reset zatrzymuje DSP przy asercji, a odpowiedź AA pojawia się po zwolnieniu.
                if ((value & 1) != 0)
                {
                    if (!_resetLatched) ResetDsp();
                    _resetLatched = true;
                }
                else if (_resetLatched) { _resetLatched = false; _output.Enqueue(0xAA); }
                break;
            case 0xC:
                if (!_resetLatched) WriteDsp(value);
                break;
        }
    }

    public override byte In(ushort port)
    {
        if (port == 0x388 || port == _basePort + 8) return base.In(0x388);
        return (port - _basePort) switch
        {
            0xA => _output.Count > 0 ? _output.Dequeue() : (byte)0xFF,
            0xC => _resetLatched || _busyCycles > 0 ? (byte)0x80 : (byte)0x00,
            0x5 when _model == SoundBlasterModel.Sb16 => ReadMixer(),
            0xE => AcknowledgeIrq(),
            0xF when _model == SoundBlasterModel.Sb16 => AcknowledgeWordIrq(),
            _ => (byte)0xFF,
        };
    }

    private byte AcknowledgeIrq()
    {
        _irq8 = false;
        _irqPending = _irq16;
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
            _paramsNeeded = _model == SoundBlasterModel.Sb16 ? Sb16ParamCount(value, ParamCount(value)) : ParamCount(value);
            if (_paramsNeeded == 0) Execute();
            return;
        }
        _params.Add(value);
        if (_params.Count == _paramsNeeded) Execute();
    }

    /// <summary>Zapisuje próbki wejściowe PCM (44 100 Hz, 16-bit mono) do bufora nagrywania ADC.</summary>
    public void WriteInputSamples(ReadOnlySpan<short> samples)
    {
        lock (_inputGate)
        {
            _inputPcm.Write(samples);
            if (!samples.IsEmpty && !_dmaRecording)
            {
                _lastInputSample = samples[^1];
            }
        }
    }

    private static int ParamCount(byte command) => command switch
    {
        0x10 or 0x40 or 0xE0 => 1,                      // DAC bezpośredni, stała czasowa, identyfikacja
        0x14 or 0x24 or 0x48 or 0x80 or 0x91 or 0x99 or 0x16 or 0x17 or 0x74 or 0x75 or 0x76 or 0x77 => 2,
        _ => 0,
    };

    private void Execute()
    {
        var command = (byte)_command;
        _command = -1;
        if (_model == SoundBlasterModel.Sb16 && ExecuteSb16(command)) return;
        switch (command)
        {
            case 0x10:
                _hold = Sample(_params[0]);
                _lastDacOutput = _outputMuted ? (short)0 : _hold;
                break;
            case 0x14: StartDma(Length(), autoInit: false, recording: false); break;
            case 0x16: case 0x17: case 0x74: case 0x75: case 0x76: case 0x77:
                StartAdpcm(Length(), command is 0x16 or 0x17 ? 2 : command is 0x76 or 0x77 ? 3 : 4,
                    (command & 1) != 0, false);
                break;
            case 0x1F: case 0x7D: case 0x7F:
                StartAdpcm(_autoBlockLength, command == 0x1F ? 2 : command == 0x7F ? 3 : 4, true, true);
                break;
            case 0x1C: StartDma(_autoBlockLength, autoInit: true, recording: false); break;
            case 0x20:
            {
                lock (_inputGate)
                {
                    int loopback = _lastLoopbackSample != 0 ? _lastLoopbackSample : (_outputMuted ? 0 : _lastDacOutput);
                    int sample = (SoundBlasterInputSource)_inputSource switch
                    {
                        SoundBlasterInputSource.OutputLoopback => loopback,
                        SoundBlasterInputSource.Combined => Math.Clamp(_lastInputSample + loopback, short.MinValue, short.MaxValue),
                        _ => _lastInputSample
                    };
                    _output.Enqueue((byte)Math.Clamp((sample >> 8) + 128, 0, 255));
                }
                break;
            }
            case 0x24: StartDma(Length(), autoInit: false, recording: true); break;
            case 0x2C: StartDma(_autoBlockLength, autoInit: true, recording: true); break;
            case 0x91: StartDma(Length(), autoInit: false, recording: false); break; // high-speed: w tym modelu tak samo jak zwykłe DMA
            case 0x90: StartDma(_autoBlockLength, autoInit: true, recording: false); break;
            case 0x99: StartDma(Length(), autoInit: false, recording: true); break;
            case 0x98: StartDma(_autoBlockLength, autoInit: true, recording: true); break;
            case 0x40: _rate = (int)Math.Min(1_000_000 / (256 - _params[0]), OutputSampleRate); UpdateRateFilter(); break;
            case 0x48: _autoBlockLength = Length(); break;
            case 0x80: _silenceRemaining = Length(); break;
            case 0xD0: if (!_word) _paused = true; break;
            case 0xD4: if (!_word) _paused = false; break;
            case 0xD1:
                _speakerOn = true;
                _outputMuted = false;
                _lastDacOutput = _hold;
                break;
            case 0xD3:
                _speakerOn = false;
                _outputMuted = true;
                _lastDacOutput = 0;
                break;
            case 0xD8: _output.Enqueue(_speakerOn ? (byte)0xFF : (byte)0x00); break;
            case 0xDA: if (!_word) _autoInit = false; break; // wyjście z auto-init po bieżącym bloku
            case 0xE0: _output.Enqueue((byte)~_params[0]); break;
            case 0xE1: _output.Enqueue(0x02); _output.Enqueue(0x01); break;
            case 0xF2: RaiseDmaIrq(false); break;
            default: break; // nieznane komendy są ignorowane (DSP nie zawiesza się)
        }
    }

    private int Length() => (_params[0] | _params[1] << 8) + 1;

    private void StartDma(int length, bool autoInit, bool recording)
    {
        _word = _signed = _stereo = false;
        _adpcmBits = 0;
        _packedRemaining = 0;
        _dmaActive = true;
        _autoInit = autoInit;
        _dmaRecording = recording;
        if (recording)
        {
            _inputPhase = 0;
            _loopbackPhase = 0;
        }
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

    private static bool ReadLatestRingSample(PcmRing ring, int toRead, Span<short> scratch, ref short lastSample)
    {
        var anyRead = false;
        var remaining = toRead;
        while (remaining > 0)
        {
            var chunk = Math.Min(remaining, scratch.Length);
            var read = ring.Read(scratch[..chunk]);
            if (read > 0)
            {
                lastSample = scratch[read - 1];
                anyRead = true;
            }

            remaining -= chunk;
        }

        return anyRead;
    }

    /// <summary>Jedna próbka DSP: pobranie z DMA (odtwarzanie) albo zapis do DMA (nagrywanie), potem aktualizacja wyjścia.</summary>
    // perf-reviewed 2026-12-18: Release SB2 10M cycles, baseline -> SB16: idle 41.0 -> 38.1 ms, PCM 37.0 -> 37.1 ms; 0 B.
    // Repeat: idle 55.2 -> 53.1 ms, PCM 53.3 -> 51.2 ms.
    private short NextDspSample()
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
                lock (_inputGate)
                {
                    _lastDacOutput = _outputMuted ? (short)0 : value;
                    var source = (SoundBlasterInputSource)_inputSource;
                    double inputStep = _rate * (_stereo ? 2 : 1) / (double)_inputSampleRate;
                    _inputPhase += 1.0 / inputStep;
                    var toReadInput = (int)_inputPhase;
                    _inputPhase -= toReadInput;
                    _loopbackPhase += 1.0 / (_step * (_stereo ? 2 : 1));
                    var toReadLoopback = (int)_loopbackPhase;
                    _loopbackPhase -= toReadLoopback;
                    Span<short> scratch = stackalloc short[64];
                    if (toReadInput > 0 && source != SoundBlasterInputSource.OutputLoopback)
                    {
                        if (!ReadLatestRingSample(_inputPcm, toReadInput, scratch, ref _lastInputSample))
                        {
                            _lastInputSample = 0;
                        }
                    }

                    int loopbackSample = 0;
                    if (source != SoundBlasterInputSource.HostInput)
                    {
                        short lb = (short)_lastLoopbackSample;
                        bool readLoopback = toReadLoopback > 0 && ReadLatestRingSample(_loopbackPcm, toReadLoopback, scratch, ref lb);
                        if (readLoopback)
                        {
                            _lastLoopbackSample = lb;
                            loopbackSample = lb;
                        }
                        else
                        {
                            int cachedLoopback = _lastLoopbackSample;
                            int dacFallback = _outputMuted ? 0 : value;
                            loopbackSample = cachedLoopback != 0 ? cachedLoopback : dacFallback;
                        }
                    }

                    int adcSample = source switch
                    {
                        SoundBlasterInputSource.OutputLoopback => loopbackSample,
                        SoundBlasterInputSource.Combined => Math.Clamp(_lastInputSample + loopbackSample, short.MinValue, short.MaxValue),
                        _ => _lastInputSample
                    };

                    var raw = (byte)Math.Clamp((adcSample >> 8) + 128, 0, 255);
                    bool written = _word ? _dma.WriteWord((ushort)(_signed ? (short)adcSample : adcSample + 32768), out _)
                        : _dma.WriteByte(_signed ? (byte)(raw ^ 0x80) : raw, out _);
                    if (written)
                    {
                        if (--_blockRemaining == 0) BlockEnded(dmaEnded: true);
                    }
                    else Underruns++;

                    value = 0;
                }
            }
            else if (TryPlaybackSample(out var sample))
            {
                value = _hold = sample;
            }
            else Underruns++;
        }

        return value;
    }

    // perf-reviewed 2026-12-31: batches interpolated output in a fixed 256-sample buffer; Release best-of-5 512 × 4096 cycles 11.966 -> 11.059 ms (7.6%), 0 B after warmup. Full-device median remains noisy (28.954 -> 45.741 ms, >36 ms spread).
    private void Tick(Span<short> pcmScratch, ref int pcmCount)
    {
        bool stereoFrame = _stereo && _dmaActive && !_paused && _silenceRemaining == 0;
        short value = NextDspSample();
        if (stereoFrame && _dmaActive)
            value = (short)((value + NextDspSample()) / 2);
        _dspIndex++;
        if (_outputMuted) value = 0;   // cisza na wyjściu; DMA i IRQ działają dalej
        if (!_dmaRecording) _lastDacOutput = value;
        // Podwyższanie próbkowania (np. 11 kHz -> 44,1 kHz): interpolacja liniowa + filtr jednobiegunowy ~0,4 * rate.
        // Samo powtarzanie próbki (zero-order hold) daje silne obrazy widma (metaliczne "buczenie").
        while (_outputPos < _dspIndex)
        {
            var frac = 1 - (_dspIndex - _outputPos);
            var interpolated = _prevValue + (value - _prevValue) * frac;
            _lowPass += _alpha * (interpolated - _lowPass);
            pcmScratch[pcmCount++] = (short)Math.Clamp(Math.Round(_lowPass), short.MinValue, short.MaxValue);
            if (pcmCount == pcmScratch.Length)
            {
                _pcm.Write(pcmScratch);
                pcmCount = 0;
            }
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
        RaiseDmaIrq(_word && dmaEnded);
    }

    public override void Advance(long cycles)
    {
        base.Advance(cycles);
        _busyCycles = Math.Max(0, _busyCycles - cycles);
        _dspRemainder += cycles * _rate;
        var ticks = _dspRemainder / _clockHz;
        _dspRemainder %= _clockHz;
        var pcmCount = 0;
        for (var tick = 0L; tick < ticks; tick++) Tick(_pcmScratch, ref pcmCount);
        if (pcmCount > 0) _pcm.Write(_pcmScratch.AsSpan(0, pcmCount));
    }

    /// <summary>Próbki karty: FM (OPL2) zmiksowany z DSP/DAC (sumowanie z ograniczeniem).</summary>
    public override int ReadSamples(Span<short> destination)
    {
        int fmCount = base.ReadSamples(destination);
        int count = MixInto(destination); // liczba próbek z DSP (jak przed wprowadzeniem FM)
        if (!destination.IsEmpty)
        {
            lock (_inputGate)
            {
                _lastLoopbackSample = destination[^1];
                if ((SoundBlasterInputSource)_inputSource != SoundBlasterInputSource.HostInput)
                {
                    _loopbackPcm.Write(destination);
                }
            }
        }

        return Math.Min(fmCount, count);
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
        ResetTransfer();
        _silenceRemaining = 0;
        _blockLength = _blockRemaining = 1;
        _autoBlockLength = DefaultAutoBlockLength;
        _rate = DefaultRate;
        UpdateRateFilter();
        _hold = 0;
        _inputPhase = 0;
        _loopbackPhase = 0;
        lock (_inputGate)
        {
            _lastInputSample = 0;
            _lastDacOutput = 0;
            _lastLoopbackSample = 0;
            _inputPcm.Clear();
            _loopbackPcm.Clear();
        }
        _busyCycles = 0;
    }

    public override void Reset()
    {
        base.Reset();
        ResetDsp();
        _resetLatched = _irqPending = false;
        Blocks = Underruns = DroppedWrites = 0;
        _dspRemainder = _dspIndex = 0;
        _outputPos = 0;
        _prevValue = _lowPass = 0;
        _pcm.Clear();
    }
}
