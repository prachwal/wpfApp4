using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.ZxSpectrum.Services;

/// <summary>
/// Snapshot of the ZX Spectrum cassette deck state.
/// </summary>
public readonly record struct ZxTapeState(bool HasTape, bool IsPlaying, string? TapeName, double ProgressPercent);

/// <summary>
/// Thread-safe host wrapper around <see cref="ZxMachine"/> managing lazy ROM discovery,
/// 50 Hz PAL frame stepping across 48K/128K/+2/+3 models, double-buffered BGRA frame publishing,
/// Beeper + AY-3-8912 audio streaming, .tap cassette deck, 8x5 keyboard matrix, and Kempston joystick.
/// </summary>
public sealed class ZxSpectrumEmulatorSession : IDisposable
{
    public const int FrameWidth = ZxUla.FrameWidth;
    public const int FrameHeight = ZxUla.FrameHeight;

    public static IReadOnlyList<ZxSpectrumModel> AvailableModels => ZxSpectrumModel.All;

    private readonly Lock _sync = new();
    private readonly Lock _frameSwapLock = new();
    private readonly WavStreamRecorder _wavRecorder = new();
    private BuiltMachine? _built;
    private uint[] _backBuffer = [];
    private uint[] _frontBuffer = [];
    private int _frontWidth;
    private int _frontHeight;
    private long _publishedFrameVersion;

    public ZxSpectrumEmulatorSession()
    {
        UpdateRomProbeStatus();
    }

    public ZxSpectrumModel SelectedModel { get; private set; } = AvailableModels[0];

    public bool HasValidRoms { get; private set; }

    public string RomSourceDescription { get; private set; } = "Missing ROMs";

    public long TotalCycles { get; private set; }

    public string? MountedTapePath { get; private set; }

    public string? LastError { get; private set; }

    public bool IsInitialized
    {
        get
        {
            lock (_sync)
            {
                return _built is not null;
            }
        }
    }

    public int AudioSampleRate
    {
        get
        {
            lock (_sync)
            {
                if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is IAudioStreamSource source)
                {
                    return source.SampleRate;
                }

                return ZxBus.SampleRateHz;
            }
        }
    }

    public bool EnsureInitialized()
    {
        lock (_sync)
        {
            return EnsureInitializedUnsafe();
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _built!.Machine.Reset();
            TotalCycles = 0;
            PublishFrameUnsafe();
        }
    }

    public void Reconfigure(ZxSpectrumModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        lock (_sync)
        {
            SelectedModel = model;
            LastError = null;
            _built = null;
            MountedTapePath = null;
            TotalCycles = 0;

            if (!EnsureInitializedUnsafe())
            {
                UpdateRomProbeStatus();
                return;
            }

            _built!.Machine.Reset();
            TotalCycles = 0;
            PublishFrameUnsafe();
        }
    }

    public bool StepAndPublishFrame()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            RunResult result = _built!.Machine.Run(SelectedModel.FrameTStates, CancellationToken.None);
            TotalCycles = _built.Machine.TotalCpuCycles;
            PublishFrameUnsafe();
            return result.Reason == StopReason.BreakpointHit;
        }
    }

    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);

    public string? StopWavRecording() => _wavRecorder.Stop();

    public bool TryCopyLatestFrameForCapture(out uint[] pixels, out int width, out int height)
    {
        lock (_frameSwapLock)
        {
            if (_frontWidth <= 0 || _frontHeight <= 0 || _frontBuffer.Length < _frontWidth * _frontHeight)
            {
                pixels = [];
                width = 0;
                height = 0;
                return false;
            }

            int pixelCount = _frontWidth * _frontHeight;
            pixels = new uint[pixelCount];
            Array.Copy(_frontBuffer, pixels, pixelCount);
            width = _frontWidth;
            height = _frontHeight;
            return true;
        }
    }

    public bool TryCopyPublishedFrame(ref long lastVersion, ref uint[] destination, out int width, out int height)
    {
        lock (_frameSwapLock)
        {
            if (_publishedFrameVersion == lastVersion || _frontWidth <= 0 || _frontHeight <= 0)
            {
                width = _frontWidth;
                height = _frontHeight;
                return false;
            }

            int pixelCount = _frontWidth * _frontHeight;
            if (destination.Length != pixelCount)
            {
                destination = new uint[pixelCount];
            }

            Array.Copy(_frontBuffer, destination, pixelCount);
            width = _frontWidth;
            height = _frontHeight;
            lastVersion = _publishedFrameVersion;
            return true;
        }
    }

    public int ReadAudioSamples(Span<short> destination)
    {
        IAudioStreamSource? source;
        lock (_sync)
        {
            source = _built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev)
                ? dev as IAudioStreamSource
                : null;
        }

        if (source is null)
        {
            destination.Clear();
            return 0;
        }

        int read = source.ReadSamples(destination);
        if (read > 0 && _wavRecorder.IsRecording)
        {
            _wavRecorder.WriteSamples(destination[..read]);
        }

        return read;
    }

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (port != 1)
        {
            return;
        }

        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is ZxBus bus)
            {
                bus.SetJoystick(port, buttons);
            }
        }
    }

    public JoystickButtons GetJoystick(int port)
    {
        if (port != 1)
        {
            return JoystickButtons.None;
        }

        lock (_sync)
        {
            return _built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is ZxBus bus
                ? bus.GetJoystick(port)
                : JoystickButtons.None;
        }
    }

    public bool LoadTape(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape)
            {
                return false;
            }

            try
            {
                byte[] data = File.ReadAllBytes(path);
                tape.Load(Path.GetFileName(path), data);
                MountedTapePath = path;
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool LoadTapeBytes(string name, ReadOnlySpan<byte> data)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape)
            {
                return false;
            }

            try
            {
                tape.Load(name, data);
                MountedTapePath = name;
                return true;
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool TapePlay()
    {
        lock (_sync)
        {
            if (_built is null || !_built.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape || !tape.HasTape)
            {
                return false;
            }

            tape.Play();
            return true;
        }
    }

    public bool TapeStop()
    {
        lock (_sync)
        {
            if (_built is null || !_built.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape)
            {
                return false;
            }

            tape.Stop();
            return true;
        }
    }

    public bool TapeRewind()
    {
        lock (_sync)
        {
            if (_built is null || !_built.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape || !tape.HasTape)
            {
                return false;
            }

            tape.Rewind();
            return true;
        }
    }

    public bool TapeEject()
    {
        lock (_sync)
        {
            LastError = null;
            if (_built is null || !_built.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape)
            {
                return false;
            }

            tape.Eject();
            MountedTapePath = null;
            return true;
        }
    }

    public ZxTapeState GetTapeState()
    {
        lock (_sync)
        {
            if (_built is null || !_built.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape)
            {
                return default;
            }

            return new ZxTapeState(tape.HasTape, tape.IsPlaying, tape.TapeName, tape.ProgressPercent);
        }
    }

    public void TypeAscii(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            if (_built!.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is ZxKeyboard keyboard)
            {
                keyboard.TypeAscii(text);
            }
        }
    }

    public void SetKey(int row, int col, bool pressed)
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            if (_built!.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is ZxKeyboard keyboard)
            {
                keyboard.SetKey(row, col, pressed);
            }
        }
    }

    public static string ReadScreenText() => string.Empty;

    private bool EnsureInitializedUnsafe()
    {
        if (_built is not null)
        {
            return true;
        }

        byte[]? romBytes = TryReadModelRom(SelectedModel);
        if (romBytes is null)
        {
            HasValidRoms = false;
            RomSourceDescription = "Missing ROMs";
            return false;
        }

        _built = ZxMachine.Create(SelectedModel, romBytes);
        HasValidRoms = true;
        RomSourceDescription = SelectedModel.RomFileName;
        TotalCycles = 0;
        return true;
    }

    private void UpdateRomProbeStatus()
    {
        string? romPath = FindRomFile("zxspectrum", SelectedModel.RomFileName);
        if (IsValidRomFile(romPath, SelectedModel.RomSizeBytes))
        {
            HasValidRoms = true;
            RomSourceDescription = SelectedModel.RomFileName;
            return;
        }

        HasValidRoms = false;
        RomSourceDescription = "Missing ROMs";
    }

    private static byte[]? TryReadModelRom(ZxSpectrumModel model)
    {
        string? path = FindRomFile("zxspectrum", model.RomFileName);
        if (!IsValidRomFile(path, model.RomSizeBytes))
        {
            return null;
        }

        try
        {
            byte[] data = File.ReadAllBytes(path!);
            return data.Length == model.RomSizeBytes ? data : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool IsValidRomFile(string? path, int expectedSize)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        return new FileInfo(path).Length == expectedSize;
    }

    private void PublishFrameUnsafe()
    {
        if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not ZxBus bus)
        {
            return;
        }

        (int width, int height) = bus.FrameSize;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        int pixelCount = width * height;
        if (_backBuffer.Length != pixelCount)
        {
            _backBuffer = new uint[pixelCount];
        }

        _ = bus.CopyFrameTo(_backBuffer);

        lock (_frameSwapLock)
        {
            (_frontBuffer, _backBuffer) = (_backBuffer, _frontBuffer);
            _frontWidth = width;
            _frontHeight = height;
            _publishedFrameVersion++;
        }
    }

    internal static string? FindRomFile(string subFolder, string fileName)
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            string candidate = Path.Combine(dir, "roms", subFolder, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }

    public void Dispose() => _wavRecorder.Dispose();
}
