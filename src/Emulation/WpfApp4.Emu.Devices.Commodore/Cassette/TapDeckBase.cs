using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Devices.Cassette;

/// <summary>Shared VICE TAP pulse decoder used by Commodore datasette implementations.</summary>
public abstract class TapDeckBase : IDevice, ICassetteDeck, ITapPlaybackSpeedControl, ITapeWarp
{
    private readonly long _clockHz;
    private readonly object _gate = new();
    private int[] _pulses = [];
    private readonly List<int> _recordedPulses = [];
    private int _index;
    private long _cyclesUntilEdge;
    private long _elapsedCycles;
    private long _totalCycles;
    private string? _name;
    private string? _path;
    private MediaFileVersion? _version;
    private bool _writable;
    private bool _hasTape;
    private bool _lastWriteLevel;
    private long _recordCyclesSinceEdge;
    private CassetteMode _mode;
    private int _playbackSpeedMultiplier = 1;

    protected TapDeckBase(long clockHz, bool startLevel = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _clockHz = clockHz;
        CurrentReadLevel = InitialReadLevel = startLevel;
    }

    public abstract string Name { get; }
    public string Label => "CAS";
    public bool HasTape { get { lock (_gate) return _hasTape; } }
    public string? ImageName { get { lock (_gate) return _name; } }
    public bool IsWritable { get { lock (_gate) return _writable; } }
    public string? ImagePath { get { lock (_gate) return _path; } }
    public abstract bool MotorOn { get; }
    public CassetteMode Mode { get { lock (_gate) return _mode; } }
    public TimeSpan Position { get { lock (_gate) return TimeSpan.FromSeconds((double)_elapsedCycles / _clockHz); } }
    public TimeSpan Length { get { lock (_gate) return TimeSpan.FromSeconds((double)_totalCycles / _clockHz); } }
    public bool PlayPressed => Mode is CassetteMode.Playing or CassetteMode.Recording;
    public bool IsTapLoaded => HasTape;
    public bool CanChangePlaybackSpeed { get { lock (_gate) return _hasTape && _mode != CassetteMode.Recording; } }
    public int PlaybackSpeedMultiplier
    {
        get { lock (_gate) return _playbackSpeedMultiplier; }
        set
        {
            if (value is not (1 or 2 or 4 or 8 or 16)) throw new ArgumentOutOfRangeException(nameof(value));
            lock (_gate) _playbackSpeedMultiplier = value;
        }
    }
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

    public bool WarpActive { get { lock (_gate) return _warpMultiplier > 1 && _mode == CassetteMode.Playing && MotorOn; } }

    protected bool InitialReadLevel { get; set; }
    protected bool CurrentReadLevel { get; set; }
    protected abstract int[] ParseImage(ReadOnlySpan<byte> data);
    protected abstract void OnPulse();
    protected abstract bool WriteLevel { get; }
    protected abstract bool IsC16Tap { get; }
    protected abstract byte PlatformId { get; }

    protected void ReplaceRecordedPulses(IReadOnlyList<int> pulses)
    {
        ArgumentNullException.ThrowIfNull(pulses);
        lock (_gate)
        {
            if (_mode != CassetteMode.Recording || !_writable) return;
            _recordedPulses.Clear();
            _recordedPulses.AddRange(pulses);
            _recordCyclesSinceEdge = 0;
            _elapsedCycles = _totalCycles = pulses.Sum(static pulse => (long)pulse);
        }
    }

    public void Insert(string path, bool writable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            if (!writable) throw new InvalidDataException("Pusta kaseta wymaga zaznaczenia Zapis.");
            File.WriteAllBytes(path, CreateTap([], IsC16Tap, PlatformId));
        }
        var pulses = ParseImage(File.ReadAllBytes(path));
        var version = writable ? MediaFileVersion.Of(path) : null;
        lock (_gate)
        {
            _pulses = pulses;
            _name = Path.GetFileName(path);
            _path = Path.GetFullPath(path);
            _version = version;
            _writable = writable;
            _hasTape = true;
            _totalCycles = _pulses.Sum(static p => (long)p);
            _mode = CassetteMode.Stopped;
            RewindLocked();
        }
    }

    protected void LoadPulses(IReadOnlyList<int> pulses, string? name)
    {
        lock (_gate)
        {
            _pulses = [.. pulses];
            _name = name;
            _path = null;
            _writable = false;
            _hasTape = name is not null;
            _totalCycles = _pulses.Sum(static p => (long)p);
            _mode = CassetteMode.Stopped;
            RewindLocked();
        }
    }

    public void Eject()
    {
        Stop();
        LoadPulses([], null);
    }
    public void Play() { lock (_gate) if (_pulses.Length > 0) _mode = CassetteMode.Playing; }
    public void Record()
    {
        lock (_gate)
        {
            if (!_writable) throw new InvalidOperationException("Kaseta ma ochronę zapisu — zaznacz Zapis i włóż ją ponownie.");
            if (!_hasTape) return;
            _recordedPulses.Clear();
            _recordCyclesSinceEdge = 0;
            _lastWriteLevel = WriteLevel;
            _elapsedCycles = 0;
            _totalCycles = 0;
            _mode = CassetteMode.Recording;
        }
    }
    public void Stop()
    {
        lock (_gate)
        {
            if (_mode == CassetteMode.Recording) FlushRecordingLocked();
            _mode = CassetteMode.Stopped;
        }
    }
    public void Rewind()
    {
        lock (_gate)
        {
            if (_mode == CassetteMode.Recording) FlushRecordingLocked();
            RewindLocked();
            _mode = CassetteMode.Stopped;
        }
    }
    public void Reset() => Rewind();

    private void RewindLocked()
    {
        _index = 0;
        _elapsedCycles = 0;
        _cyclesUntilEdge = _pulses.Length > 0 ? _pulses[0] : 0;
        CurrentReadLevel = InitialReadLevel;
    }

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        var motorOn = MotorOn;
        var pulseCount = 0;
        lock (_gate)
        {
            if (!motorOn) return;
            if (_mode == CassetteMode.Recording)
            {
                var level = WriteLevel;
                if (level != _lastWriteLevel)
                {
                    AppendRecordedPulseLocked(_recordCyclesSinceEdge);
                    _recordCyclesSinceEdge = 0;
                    _lastWriteLevel = level;
                }
                _recordCyclesSinceEdge += cycles;
                _elapsedCycles += cycles;
                _totalCycles = Math.Max(_totalCycles, _elapsedCycles);
                return;
            }
            if (_mode != CassetteMode.Playing) return;
            var remaining = checked(cycles * _playbackSpeedMultiplier);
            while (remaining > 0 && _index < _pulses.Length)
            {
                var step = Math.Min(remaining, _cyclesUntilEdge);
                _cyclesUntilEdge -= step;
                _elapsedCycles += step;
                remaining -= step;
                if (_cyclesUntilEdge > 0) continue;
                pulseCount++;
                _index++;
                if (_index < _pulses.Length) _cyclesUntilEdge = _pulses[_index];
            }
            if (_index >= _pulses.Length) _mode = CassetteMode.Stopped;
        }
        for (var i = 0; i < pulseCount; i++) OnPulse();
    }

    private void AppendRecordedPulseLocked(long cycles)
    {
        while (cycles > 0)
        {
            var chunk = (int)Math.Min(cycles, 0xFFFFFF);
            _recordedPulses.Add(chunk);
            cycles -= chunk;
        }
    }

    private void FlushRecordingLocked()
    {
        if (_path is null) return;
        var tap = CreateTap(_recordedPulses, IsC16Tap, PlatformId);
        var target = _version!.PathToWrite(_path);
        var temporaryPath = target + ".tmp";
        File.WriteAllBytes(temporaryPath, tap);
        File.Move(temporaryPath, target, overwrite: true);
        _version.Wrote(_path, target);
        if (target != _path) _name = Path.GetFileName(target);
        _path = target;
        _pulses = [.. _recordedPulses];
        _index = _pulses.Length;
        _cyclesUntilEdge = 0;
        _elapsedCycles = _totalCycles = _pulses.Sum(static p => (long)p);
    }

    public static int[] ParseTap(ReadOnlySpan<byte> data, bool allowC16)
    {
        var isC64 = data.Length >= 12 && data[..12].SequenceEqual("C64-TAPE-RAW"u8);
        var isC16 = data.Length >= 12 && data[..12].SequenceEqual("C16-TAPE-RAW"u8);
        if (data.Length < 20 || (!isC64 && !(allowC16 && isC16)))
            throw new InvalidDataException(allowC16 ? "To nie jest plik TAP (brak nagłówka C16-TAPE-RAW / C64-TAPE-RAW)." : "To nie jest plik TAP (brak nagłówka C64-TAPE-RAW).");

        var version = data[12];
        if ((isC64 && version > 1) || (isC16 && version != 2))
            throw new InvalidDataException("Nieprawidłowa kombinacja nagłówka i wersji TAP.");
        var declaredSize = BitConverter.ToInt32(data[16..20]);
        if (declaredSize < 0 || declaredSize > data.Length - 20) throw new InvalidDataException("Nieprawidłowy rozmiar danych TAP.");
        var end = 20 + declaredSize;
        var pulses = new List<int>(declaredSize);
        for (var i = 20; i < end; i++)
        {
            if (data[i] != 0) pulses.Add(data[i] * 8);
            else if (version >= 1)
            {
                if (i + 3 >= end) throw new InvalidDataException("Niepełny rozszerzony impuls TAP.");
                var cycles = data[i + 1] | (data[i + 2] << 8) | (data[i + 3] << 16);
                if (cycles == 0) throw new InvalidDataException("Rozszerzony impuls TAP ma zerową długość.");
                pulses.Add(cycles);
                i += 3;
            }
            else pulses.Add(256 * 8);
        }
        return [.. pulses];
    }

    /// <summary>Encodes pulse lengths as a VICE TAP image (v2 for C16/Plus4, otherwise v1).</summary>
    public static byte[] CreateTap(IEnumerable<int> pulseCycles, bool c16, byte? platform = null)
    {
        ArgumentNullException.ThrowIfNull(pulseCycles);
        var pulses = pulseCycles.ToArray();
        if (pulses.Any(static p => p <= 0 || p > 0xFFFFFF))
            throw new ArgumentOutOfRangeException(nameof(pulseCycles), "TAP wymaga dodatnich impulsów do 24 bitów.");
        var platformId = platform ?? (c16 ? (byte)2 : (byte)0);
        if (platformId > 5 || (c16 ? platformId != 2 : platformId == 2))
            throw new ArgumentOutOfRangeException(nameof(platform), "Platforma TAP nie pasuje do sygnatury obrazu.");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(c16 ? "C16-TAPE-RAW"u8 : "C64-TAPE-RAW"u8);
        writer.Write(c16 ? (byte)2 : (byte)1);
        writer.Write(platformId);
        writer.Write((byte)0);
        writer.Write((byte)0);
        var encodedSize = pulses.Sum(static p => p is >= 1 and <= 2040 && p % 8 == 0 ? 1 : 4);
        writer.Write(encodedSize);
        foreach (var pulse in pulses)
        {
            if (pulse <= 2040 && pulse % 8 == 0) writer.Write((byte)(pulse / 8));
            else
            {
                writer.Write((byte)0);
                writer.Write((byte)pulse);
                writer.Write((byte)(pulse >> 8));
                writer.Write((byte)(pulse >> 16));
            }
        }
        return stream.ToArray();
    }
}
