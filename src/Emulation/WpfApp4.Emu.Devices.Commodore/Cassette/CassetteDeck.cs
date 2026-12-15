using System.Collections;
using System.IO;
using System.Security.Cryptography;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Cassette;

/// <summary>
/// Magnetofon kasetowy 5150. Transport (Play/Record/Stop/Rewind) steruje GUI, silnik (REMOTE) komputer przez PB3 portu 61h (0 = włączony).
/// Taśma jedzie w Playing/Recording tylko przy włączonym silniku; przewijanie działa zawsze. <see cref="Advance"/> woła magistrala maszyny.
/// Odtwarzanie: próbki WAV (pierwszy kanał, histereza ±4%) → wejście PC4 portu 62h; BIOS sam dekoduje impulsy.
/// Nagrywanie: wyjście timera 2 próbkowane do WAV 8-bit mono 22 050 Hz.
/// </summary>
/// <param name="motorOn">PB3 portu 61h = 0.</param>
/// <param name="dataIn">Ustawia wejście danych kasety (PC4 portu 62h).</param>
/// <param name="dataOut">Wyjście danych kasety (OUT timera 2).</param>
public sealed class CassetteDeck(Func<bool> motorOn, Action<bool> dataIn, Func<bool> dataOut, long clockHz, string label = "CAS", bool supportsTapPlaybackSpeed = false, Func<byte>? sampleOut = null, Action? tapPulseIn = null, bool tapPulsesFromFullWriteCycle = false) : IDevice, ICassetteDeck, ITapPlaybackSpeedControl, ITapeWarp
{
    private int _warpMultiplier = 1;

    public int WarpMultiplier
    {
        get { lock (_gate) return _warpMultiplier; }
        set
        {
            if (value is not (1 or 2 or 4 or 8 or 16)) throw new ArgumentOutOfRangeException(nameof(value));
            lock (_gate) _warpMultiplier = value;
        }
    }

    public bool WarpActive { get { lock (_gate) return _warpMultiplier > 1 && _mode == CassetteMode.Playing && motorOn(); } }

    /// <summary>Przewijanie jest tyle razy szybsze od odtwarzania.</summary>
    public const double RewindSpeed = 30;
    public const int RecordSampleRate = 22_050;
    /// <summary>Strona C60 = 30 minut; nagrywanie kończy się z taśmą „na końcu”.</summary>
    public const double MaxRecordSeconds = 30 * 60;
    private const byte HighSample = 0xC0, LowSample = 0x40, SilenceSample = 0x80;

    private readonly object _gate = new(); // ponytail: jeden zamek na całe urządzenie (UI ↔ wątek emulacji); zrzut WAV przy Stop trzyma go przez czas zapisu pliku
    private WavInfo? _wav;
    private string? _path;
    private MediaFileVersion? _version;
    private string? _mediaSha256;
    private CassetteMode _mode;
    private double _position; // sekundy
    private double _length;
    private volatile bool _moving;
    private BitArray? _signal;     // próbki odtwarzania: true = poziom wysoki
    private bool? _lastInput;
    private List<byte>? _recording; // zawartość WAV w trakcie nagrywania (8-bit mono 22 050 Hz)
    private long _recordIndex;
    private bool _dirty;
    private int[] _tapPulses = [];
    private List<int>? _tapRecording;
    private long _tapRecordCycles;
    private int _tapIndex;
    private long _tapCyclesUntilEdge;
    private bool _tapLevel = true;
    private bool _tapWriteLevel;
    private bool _hasTap;
    private readonly bool _supportsTapPlaybackSpeed = supportsTapPlaybackSpeed;
    private readonly bool _tapPulsesFromFullWriteCycle = tapPulsesFromFullWriteCycle;
    private int _tapPlaybackSpeedMultiplier = 1;

    public string Name => "Cassette deck";
    public string Label => label;
    public bool HasTape { get { lock (_gate) return _wav is not null || _hasTap; } }
    public string? ImageName { get { lock (_gate) return _path is null ? null : Path.GetFileName(_path); } }
    public bool IsWritable { get; private set; }
    public string? ImagePath { get { lock (_gate) return _path; } }
    public bool MotorOn => motorOn();
    public CassetteMode Mode { get { lock (_gate) return _mode; } }
    public TimeSpan Position { get { lock (_gate) return TimeSpan.FromSeconds(_position); } }
    public TimeSpan Length { get { lock (_gate) return TimeSpan.FromSeconds(_length); } }
    public bool IsTapLoaded { get { lock (_gate) return _supportsTapPlaybackSpeed && _hasTap; } }
    public bool CanChangePlaybackSpeed { get { lock (_gate) return _supportsTapPlaybackSpeed && _hasTap && _mode != CassetteMode.Recording; } }
    public int PlaybackSpeedMultiplier
    {
        get { lock (_gate) return _tapPlaybackSpeedMultiplier; }
        set
        {
            if (value is not (1 or 2 or 4 or 8 or 16)) throw new ArgumentOutOfRangeException(nameof(value));
            if (!_supportsTapPlaybackSpeed) throw new InvalidOperationException("TAP playback speed control is disabled for this cassette deck.");
            lock (_gate) _tapPlaybackSpeedMultiplier = value;
        }
    }

    public void Insert(string path, bool writable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var extension = Path.GetExtension(path);
        if (string.Equals(extension, ".tap", StringComparison.OrdinalIgnoreCase) || string.Equals(extension, ".cdt", StringComparison.OrdinalIgnoreCase))
        {
            var cdt = string.Equals(extension, ".cdt", StringComparison.OrdinalIgnoreCase);
            if (!File.Exists(path))
            {
                if (cdt) throw new InvalidDataException("Brak pliku CDT.");
                if (!writable) throw new InvalidDataException("Pusta kaseta wymaga zaznaczenia Zapis.");
                File.WriteAllBytes(path, TapDeckBase.CreateTap([], c16: false));
            }
            var bytes = File.ReadAllBytes(path);
            // CDT jest tylko do odczytu (writable ignorowane); impulsy liczone w zegarze maszyny.
            var pulses = cdt ? TzxPulses.Parse(bytes, clockHz) : TapDeckBase.ParseTap(bytes, allowC16: false);
            lock (_gate)
            {
                FlushRecording();
                _wav = null;
                _signal = null;
                _tapPulses = pulses;
                _tapRecording = null;
                _hasTap = true;
                _tapIndex = 0;
                _tapCyclesUntilEdge = pulses.Length > 0 ? pulses[0] : 0;
                _tapLevel = true;
                _path = path;
                _mediaSha256 = Convert.ToHexString(SHA256.HashData(bytes));
                _version = writable && !cdt ? MediaFileVersion.Of(path) : null;
                IsWritable = writable && !cdt;
                _mode = CassetteMode.Stopped;
                _position = 0;
                _length = (double)pulses.Sum(static p => (long)p) / clockHz;
                _moving = false;
                _lastInput = true;
            }
            dataIn(true);
            return;
        }
        if (!File.Exists(path))
        {
            if (!writable) throw new InvalidDataException("Pusta kaseta wymaga zaznaczenia Zapis.");
            File.WriteAllBytes(path, WavInfo.EmptyHeader(RecordSampleRate));
        }
        WavInfo info;
        BitArray signal;
        string mediaSha256;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            mediaSha256 = Convert.ToHexString(SHA256.HashData(stream));
            stream.Position = 0;
            info = WavInfo.Read(stream);
            signal = LoadSignal(stream, info);
        }
        lock (_gate)
        {
            FlushRecording();
            _wav = info;
            _tapPulses = [];
            _tapRecording = null;
            _hasTap = false;
            _tapIndex = 0;
            _tapCyclesUntilEdge = 0;
            _path = path;
            _mediaSha256 = mediaSha256;
            _version = writable ? MediaFileVersion.Of(path) : null;
            _signal = signal;
            IsWritable = writable;
            _mode = CassetteMode.Stopped;
            _position = 0;
            _length = info.Duration.TotalSeconds;
            _moving = false;
        }
    }

    public void Eject()
    {
        lock (_gate)
        {
            FlushRecording();
            _wav = null;
            _tapPulses = [];
            _tapRecording = null;
            _hasTap = false;
            _tapIndex = 0;
            _tapCyclesUntilEdge = 0;
            _path = null;
            _mediaSha256 = null;
            _signal = null;
            IsWritable = false;
            _mode = CassetteMode.Stopped;
            _position = _length = 0;
            _moving = false;
        }
    }

    public void Play() => Set(CassetteMode.Playing);

    public void Record()
    {
        if (!IsWritable) throw new InvalidOperationException("Kaseta ma ochronę zapisu — zaznacz Zapis i włóż ją ponownie.");
        lock (_gate)
        {
            if (_hasTap)
            {
                _tapRecording = [];
                _tapRecordCycles = 0;
                _tapWriteLevel = dataOut();
                _tapIndex = 0;
                _tapCyclesUntilEdge = 0;
                _position = 0;
                _length = 0;
                _mode = CassetteMode.Recording;
                _moving = true;
                return;
            }
            if (_wav is null) return;
            if (_wav is not { Channels: 1, BitsPerSample: 8, SampleRate: RecordSampleRate })
                throw new InvalidOperationException("Nagrywać można tylko na pustą kasetę lub nagraną przez emulator (WAV 8-bit mono 22 050 Hz).");
            _recording ??= ReadSamples(_path!, _wav);
            _recordIndex = (long)(_position * RecordSampleRate);
        }
        Set(CassetteMode.Recording);
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_mode == CassetteMode.Recording) FlushRecording();
        }
        Set(CassetteMode.Stopped);
    }

    public void Rewind() => Set(CassetteMode.Rewinding);

    public void Reset()
    {
        lock (_gate) { FlushRecording(); _mode = CassetteMode.Stopped; _moving = false; }
    }

    /// <summary>Captures transport and pending recording data without writing the mounted file.</summary>
    public CassetteDeckState CaptureState()
    {
        lock (_gate)
        {
            ValidateMedia();
            return new(clockHz, _path, _mediaSha256, IsWritable, _hasTap, _mode, _position, _length, _moving,
                _lastInput, _recording?.ToArray(), _recordIndex, _dirty, _tapRecording?.ToArray(),
                _tapRecordCycles, _tapIndex, _tapCyclesUntilEdge, _tapLevel, _tapWriteLevel,
                _warpMultiplier, _tapPlaybackSpeedMultiplier);
        }
    }

    /// <summary>Checks the mounted image and transport state before modifying the deck.</summary>
    public void ValidateState(CassetteDeckState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (_gate)
        {
            if (state.ClockHz != clockHz || state.Path != _path || state.MediaSha256 != _mediaSha256
                || state.Writable != IsWritable || state.IsTap != _hasTap
                || !Enum.IsDefined(state.Mode) || !double.IsFinite(state.Position) || state.Position < 0
                || !double.IsFinite(state.Length) || state.Length < 0
                || state.Moving != (state.Mode != CassetteMode.Stopped)
                || state.RecordIndex is < 0 or > int.MaxValue || state.TapRecordCycles < 0 || state.TapCyclesUntilEdge < 0
                || state.TapIndex < 0 || state.TapIndex > _tapPulses.Length
                || state.WarpMultiplier is not (1 or 2 or 4 or 8 or 16)
                || state.TapPlaybackSpeedMultiplier is not (1 or 2 or 4 or 8 or 16)
                || (state.Mode != CassetteMode.Stopped && _path is null)
                || (state.Mode == CassetteMode.Recording && !IsWritable)
                || (state.Mode == CassetteMode.Recording && (state.IsTap ? state.TapRecording is null : state.Recording is null))
                || (state.TapRecording is not null && Array.Exists(state.TapRecording, static pulse => pulse <= 0))
                || (state.TapRecording is not null && !_hasTap)
                || (state.Recording is not null && _hasTap))
                throw new InvalidDataException("Cassette state does not match the mounted media or transport.");
            ValidateMedia();
        }
    }

    public void RestoreState(CassetteDeckState state)
    {
        lock (_gate)
        {
            ValidateState(state);
            _mode = state.Mode;
            _position = state.Position;
            _length = state.Length;
            _moving = state.Moving;
            _lastInput = state.LastInput;
            _recording = state.Recording is null ? null : [.. state.Recording];
            _recordIndex = state.RecordIndex;
            _dirty = state.Dirty;
            _tapRecording = state.TapRecording is null ? null : [.. state.TapRecording];
            _tapRecordCycles = state.TapRecordCycles;
            _tapIndex = state.TapIndex;
            _tapCyclesUntilEdge = state.TapCyclesUntilEdge;
            _tapLevel = state.TapLevel;
            _tapWriteLevel = state.TapWriteLevel;
            _warpMultiplier = state.WarpMultiplier;
            _tapPlaybackSpeedMultiplier = state.TapPlaybackSpeedMultiplier;
            if (IsWritable && _path is not null) _version = MediaFileVersion.Of(_path);
        }
    }

    private void ValidateMedia()
    {
        if (_path is not null && (!File.Exists(_path) || FileHash(_path) != _mediaSha256))
            throw new InvalidDataException("The mounted cassette image has changed.");
    }

    private static string FileHash(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public void Advance(long cycles)
    {
        if (!_moving || cycles <= 0) return;
        var seconds = (double)cycles / clockHz;
        bool? input = null;
        List<bool>? tapEdges = null;
        lock (_gate)
        {
            switch (_mode)
            {
                case CassetteMode.Playing when motorOn():
                    if (_tapPulses.Length > 0)
                    {
                        var remaining = checked(cycles * (_supportsTapPlaybackSpeed ? _tapPlaybackSpeedMultiplier : 1));
                        while (remaining > 0 && _tapIndex < _tapPulses.Length)
                        {
                            var step = Math.Min(remaining, _tapCyclesUntilEdge);
                            _tapCyclesUntilEdge -= step;
                            _position += (double)step / clockHz;
                            remaining -= step;
                            if (_tapCyclesUntilEdge > 0) continue;
                            _tapLevel = !_tapLevel;
                            (tapEdges ??= []).Add(_tapLevel);
                            _tapIndex++;
                            if (_tapIndex < _tapPulses.Length) _tapCyclesUntilEdge = _tapPulses[_tapIndex];
                        }
                        if (_tapIndex >= _tapPulses.Length) { _position = _length; _mode = CassetteMode.Stopped; _moving = false; }
                        break;
                    }
                    _position += seconds;
                    if (_position >= _length) { _position = _length; _mode = CassetteMode.Stopped; _moving = false; }
                    else if (_signal is not null && _wav is not null)
                    {
                        var index = (long)(_position * _wav.SampleRate);
                        if (index < _signal.Length) input = _signal[(int)index];
                    }
                    break;
                case CassetteMode.Recording when motorOn():
                    if (_hasTap)
                    {
                        var writeLevel = dataOut();
                        if (writeLevel != _tapWriteLevel)
                        {
                            if (_tapPulsesFromFullWriteCycle)
                            {
                                _tapRecordCycles += cycles;
                                if (writeLevel)
                                {
                                    AppendTapPulse(_tapRecordCycles);
                                    _tapRecordCycles = 0;
                                }
                            }
                            else
                            {
                                AppendTapPulse(_tapRecordCycles);
                                _tapRecordCycles = cycles;
                            }
                            _tapWriteLevel = writeLevel;
                        }
                        else _tapRecordCycles += cycles;
                        _position += seconds;
                        _length = Math.Max(_length, _position);
                        if (_position >= MaxRecordSeconds)
                        {
                            _position = MaxRecordSeconds;
                            FlushRecording();
                            _mode = CassetteMode.Stopped;
                            _moving = false;
                        }
                        break;
                    }
                    _position += seconds;
                    AppendSample(sampleOut?.Invoke() ?? (dataOut() ? HighSample : LowSample));
                    if (_position >= MaxRecordSeconds) { _position = MaxRecordSeconds; FlushRecording(); _mode = CassetteMode.Stopped; _moving = false; }
                    break;
                case CassetteMode.Rewinding:
                    _position -= seconds * RewindSpeed;
                    if (_position <= 0)
                    {
                        _position = 0; _mode = CassetteMode.Stopped; _moving = false;
                        if (_tapPulses.Length > 0) { _tapIndex = 0; _tapCyclesUntilEdge = _tapPulses[0]; _tapLevel = true; _lastInput = null; }
                    }
                    break;
            }
        }
        if (input is { } level && level != _lastInput) { _lastInput = level; dataIn(level); }
        if (tapEdges is not null)
        {
            if (tapPulseIn is not null)
            {
                foreach (var _ in tapEdges) tapPulseIn();
            }
            else
            {
                foreach (var edge in tapEdges) { _lastInput = edge; dataIn(edge); }
            }
        }
    }

    // Dopisuje próbki do bieżącej pozycji taśmy (wołane pod zamkiem, tylko w trybie Recording).
    private void AppendSample(byte level)
    {
        var target = (long)(_position * RecordSampleRate);
        var buffer = _recording!;
        for (; _recordIndex < target; _recordIndex++)
        {
            while (buffer.Count <= _recordIndex) buffer.Add(SilenceSample);
            buffer[(int)_recordIndex] = level;
        }
        _dirty = true;
        _length = Math.Max(_length, (double)buffer.Count / RecordSampleRate);
    }

    private void Set(CassetteMode mode)
    {
        lock (_gate)
        {
            if (_wav is null && !_hasTap) return;
            _mode = mode;
            _moving = mode != CassetteMode.Stopped;
        }
    }

    // Zapis nagrania do pliku przez plik tymczasowy (awaria nie zostawia uciętego WAV) i odświeżenie sygnału do odtwarzania. Pod zamkiem.
    private void FlushRecording()
    {
        if (_hasTap && _tapRecording is not null && _path is not null)
        {
            _tapRecordCycles = 0;
            var tap = TapDeckBase.CreateTap(_tapRecording, c16: false);
            var tapTarget = _version!.PathToWrite(_path);
            var tapTemp = tapTarget + ".tmp";
            File.WriteAllBytes(tapTemp, tap);
            File.Move(tapTemp, tapTarget, overwrite: true);
            _version.Wrote(_path, tapTarget);
            _path = tapTarget;
            _mediaSha256 = FileHash(_path);
            _tapPulses = [.. _tapRecording];
            _tapRecording = null;
            _tapIndex = _tapPulses.Length;
            _tapCyclesUntilEdge = 0;
            _position = (double)_tapPulses.Sum(static p => (long)p) / clockHz;
            _length = _position;
            return;
        }
        if (_recording is null || !_dirty || _path is null) { if (_mode != CassetteMode.Recording) _recording = null; return; }
        var header = WavInfo.EmptyHeader(RecordSampleRate);
        BitConverter.TryWriteBytes(header.AsSpan(4), 36 + _recording.Count);
        BitConverter.TryWriteBytes(header.AsSpan(40), _recording.Count);
        var wavTarget = _version!.PathToWrite(_path);
        var temp = wavTarget + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
        {
            stream.Write(header);
            stream.Write(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_recording));
        }
        File.Move(temp, wavTarget, overwrite: true);
        _version.Wrote(_path, wavTarget);
        _path = wavTarget;
        _mediaSha256 = FileHash(_path);
        _dirty = false;
        using var read = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        _wav = WavInfo.Read(read);
        _signal = LoadSignal(read, _wav);
        _recording = null;
    }

    private void AppendTapPulse(long cycles)
    {
        if (cycles <= 0) return;
        _tapRecording!.Add((int)Math.Min(cycles, 0xFFFFFF));
    }

    private static List<byte> ReadSamples(string path, WavInfo wav)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        stream.Position = wav.DataOffset;
        var data = new byte[wav.DataLength];
        stream.ReadExactly(data);
        return [.. data];
    }

    /// <summary>Poziom logiczny na wejściu komparatora: przejścia z histerezą ±4% pełnej skali, pierwszy kanał.</summary>
    internal static BitArray LoadSignal(Stream stream, WavInfo wav)
    {
        var bits = new BitArray((int)Math.Min(wav.Frames, int.MaxValue));
        stream.Position = wav.DataOffset;
        using var reader = new BufferedStream(stream, 1 << 16);
        var frame = new byte[wav.FrameSize];
        var high = false;
        for (var index = 0; index < bits.Length; index++)
        {
            reader.ReadExactly(frame);
            var value = wav.BitsPerSample == 8 ? (frame[0] - 128) / 128.0 : BitConverter.ToInt16(frame, 0) / 32768.0;
            if (value > 0.04) high = true;
            else if (value < -0.04) high = false;
            bits[index] = high;
        }
        return bits;
    }
}
