using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Machines.SordM5;
using WpfApp4.Services;

namespace WpfApp4.Modules.SordM5.Services;

public sealed record SordM5SaveState(
    int Version,
    long TotalCycles,
    SordM5Snapshot Machine,
    string? CartridgePath,
    byte[]? CartridgeImage,
    string? TapePath = null,
    SordFd5MediaState? Disk = null);

public sealed partial class SordM5EmulatorSession : IRasterMachineSession, IMachineDebugSession, IMediaHolder, IWavRecordingSession, IEmulatorProfileSelector, IDisposable, IMatrixKeyboard
{
    private const int SaveStateVersion = 1;
    private const int FrameRate = 60;

    private static readonly string[] RegisterNames =
    [
        "AF", "BC", "DE", "HL",
        "AF'", "BC'", "DE'", "HL'",
        "IX", "IY", "SP", "PC",
        "I", "R", "IFF1", "IFF2", "IM"
    ];

    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly JoystickButtons[] _remoteButtons = new JoystickButtons[2];
    private readonly JoystickButtons[] _gamepadButtons = new JoystickButtons[2];

    private SordM5Machine _machine;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private string? _tapePath;
    public string? TapePath { get { lock (_sync) return _tapePath; } }
    private long _frameVersion;
    private bool _disposed;
    private string _currentProfile = SordM5Machine.ProfileSordM5;

    public SordM5EmulatorSession(ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        Profiles =
        [
            new(SordM5Machine.ProfileSordM5, "Sord M5"),
            new(SordM5Machine.ProfileSordM532k, "Sord M5 (32K RAM)")
        ];
        _machine = CreateMachine(_currentProfile);
        _printerHost = new(PrinterTransport.Centronics, AttachPrinter);
        _printerHost.Changed += OnPrinterChanged;
        MediaLocks.Register(this);
    }

    public int FrameWidth => Tms9918a.FrameWidth;
    public int FrameHeight => Tms9918a.FrameHeight;
    public int FramesPerSecond => FrameRate;
    public int ClockHz => SordM5Bus.ClockHz;
    public string CpuArchitecture => "Zilog Z80";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => Z80Monitor.Instance;
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }
    internal JoystickButtons GetJoystickButtons(int port) { lock (_sync) return port is 1 or 2 ? (_remoteButtons[port - 1] | _gamepadButtons[port - 1]) : JoystickButtons.None; }
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public IReadOnlyList<RomFileSpec> SystemRomFiles(string profileId) => [new("bios", ["sordm5/bios.rom"])];
    public IReadOnlyList<string> AvailableProfileIds { get; } = [SordM5Machine.ProfileSordM5, SordM5Machine.ProfileSordM532k];
    public string SelectedProfileId => _currentProfile;
    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgeImage is not null; } }
    public string? CartridgePath { get { lock (_sync) return _cartridgePath; } }
    public string? LastError { get; private set; }
    public int AudioSampleRate { get { lock (_sync) return _machine.SampleRate; } }
    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> uses = [];
                if (_cartridgePath is not null) uses.Add(new("cartridge", _cartridgePath, false));
                if (_tapePath is not null) uses.Add(new("tape", _tapePath, false));
                if (_disk is { } disk) uses.Add(new("drive0", disk.Path, disk.Image.IsWritable));
                return uses;
            }
        }
    }

    public bool SelectProfile(string profileId)
    {
        string? normalized = profileId switch
        {
            _ when string.Equals(profileId, SordM5Machine.ProfileSordM5, StringComparison.OrdinalIgnoreCase) => SordM5Machine.ProfileSordM5,
            _ when string.Equals(profileId, SordM5Machine.ProfileSordM532k, StringComparison.OrdinalIgnoreCase) => SordM5Machine.ProfileSordM532k,
            _ => null
        };
        if (normalized is null)
        {
            return false;
        }

        lock (_sync)
        {
            _currentProfile = normalized;
            ReplaceMachine(CreateMachine(_currentProfile, _cartridgeImage));
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
        }
        StateChanged?.Invoke();
        return true;
    }

    public void PowerCycle()
    {
        lock (_sync)
        {
            ReplaceMachine(CreateMachine(_currentProfile, _cartridgeImage));
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _machine.Reset();
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    public bool StepFrame()
    {
        Func<int, JoystickButtons>? perPort = HostGamepadForPort;
        JoystickButtons pad1 = perPort is not null ? perPort(1) : (HostGamepad?.Invoke() ?? JoystickButtons.None);
        JoystickButtons pad2 = perPort is not null ? perPort(2) : JoystickButtons.None;
        lock (_sync)
        {
            ServeSerial();
            _gamepadButtons[0] = pad1;
            _gamepadButtons[1] = pad2;
            ApplyInputsUnsafe();
            BreakpointHit = false;

            if (_breakpoints.Count == 0)
            {
                _ = _machine.Machine.Run(SordM5Bus.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < SordM5Bus.CyclesPerFrame)
                {
                    long step = _machine.Machine.RunInstruction();
                    if (step <= 0) break;
                    cycles += step;
                    if (_breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter))
                    {
                        BreakpointHit = true;
                        break;
                    }
                }
            }

            _frameVersion++;
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            ServeSerial();
            _machine.Machine.RunInstruction();
            _frameVersion++;
        }
    }

    public bool TypeText(string text) => false;
    public string ReadScreenText() => string.Empty;

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        lock (_sync)
        {
            long currentVersion = _frameVersion;
            if (currentVersion == lastVersion) return false;
            _machine.CopyFrameTo(bgra);
            lastVersion = currentVersion;
            return true;
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            var state = new SordM5SaveState(
                SaveStateVersion,
                TotalCycles,
                _machine.Capture(),
                _cartridgePath,
                _cartridgeImage, _tapePath, CaptureDisk());
            return JsonSerializer.SerializeToUtf8Bytes(state);
        }
    }

    public void LoadState(byte[] data)
    {
        try
        {
            var state = JsonSerializer.Deserialize<SordM5SaveState>(data);
            if (state is not null)
            {
                lock (MediaLocks.Sync)
                lock (_sync)
                {
                    if (state.TapePath is not null) MediaLocks.Claim(this, "tape", state.TapePath, false);
                    _cartridgePath = state.CartridgePath;
                    _tapePath = state.TapePath;
                    _cartridgeImage = state.CartridgeImage;
                    SerialSocket.Serve(null);
                    _machine = CreateMachine(_currentProfile, _cartridgeImage);
                    RestoreDisk(state.Disk);
                    _machine.Restore(state.Machine);
                    AttachPrinter(null, _printerHost.Capture);
                    ApplyInputsUnsafe();
                    _frameVersion++;
                    BreakpointHit = false;
                }
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    public bool InsertCartridge(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            byte[] data = File.ReadAllBytes(path);
            lock (_sync)
            {
                if (_machine.Bus.Si5HasRom && (!_machine.Bus.Si5ExternalMemorySelect || data.Length > 0x4000))
                {
                    LastError = "Disconnect SI-5 ROM before inserting a cartridge.";
                    return false;
                }
                _cartridgeImage = data;
                _cartridgePath = path;
                ReplaceMachine(CreateMachine(_currentProfile, data));
                ApplyInputsUnsafe();
                LastError = null;
                _frameVersion++;
                BreakpointHit = false;
            }
            StateChanged?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public bool EjectCartridge()
    {
        lock (_sync)
        {
            _cartridgeImage = null;
            _cartridgePath = null;
            ReplaceMachine(CreateMachine(_currentProfile));
            ApplyInputsUnsafe();
            LastError = null;
            _frameVersion++;
            BreakpointHit = false;
        }
        StateChanged?.Invoke();
        return true;
    }

    public bool LoadTape(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            if (Path.GetExtension(fullPath).ToLowerInvariant() is not (".cas" or ".wav")) return false;
            byte[] data = File.ReadAllBytes(fullPath);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "tape", fullPath, false);
                _machine.Bus.Cassette.Load(data);
                _tapePath = fullPath;
                LastError = null;
            }
            return true;
        }
        catch (MediaInUseException) { LastError = MediaInUseException.MessageKey; return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { LastError = ex.Message; return false; }
    }

    public bool TapeControl(string action)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (action.Equals("record", StringComparison.OrdinalIgnoreCase)) { _machine.Bus.TapeRecorder.Start(); return true; }
            if (action.Equals("stop", StringComparison.OrdinalIgnoreCase) && _machine.Bus.TapeRecorder.IsRecording)
            { _machine.Bus.TapeRecorder.Stop(); return true; }
            if (_tapePath is null) return false;
            switch (action.ToLowerInvariant())
            {
                case "play": _machine.Bus.Cassette.Play(); break;
                case "stop": _machine.Bus.Cassette.Stop(); break;
                case "rewind": _machine.Bus.Cassette.Rewind(); break;
                case "eject": _machine.Bus.Cassette.Rewind(); _tapePath = null; break;
                default: return false;
            }
            return true;
        }
    }

    public bool SaveTape(string filePath)
    {
        lock (_sync)
        {
            var recorder = _machine.Bus.TapeRecorder;
            if (!recorder.HasSignal) { LastError = "No cassette signal recorded."; return false; }
            if (!TapeWaveFile.Save(filePath, recorder.ToWave(SordM5Bus.ClockHz)))
            {
                LastError = "The recording could not be saved to a new WAV file.";
                return false;
            }
            recorder.Stop(); LastError = null; return true;
        }
    }

    private void ReplaceMachine(SordM5Machine machine)
    {
        if (_tapePath is not null) machine.Bus.Cassette.Restore(_machine.Bus.Cassette.Capture());
        machine.Bus.SetSi5Attached(_machine.Bus.Si5 is not null, _machine.Bus.GetSi5Rom(), _machine.Bus.Si5ExternalMemorySelect);
        if (_machine.Bus.Fd5 is null) machine.Bus.DetachFd5();
        if (_machine.Bus.Fd5 is not null && machine.Bus.Fd5 is null && TryLoadLocalRom("fd5.rom") is { } rom)
            machine.Bus.AttachFd5(rom);
        if (_machine.Bus.Pi5 is not null) machine.Bus.AttachPi5();
        SerialSocket.Serve(null);
        _machine = machine;
        ConnectDisk();
        AttachPrinter(null, _printerHost.Capture);
    }

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        lock (_sync)
        {
            if (port is 1 or 2)
            {
                _remoteButtons[port - 1] = buttons;
                ApplyInputsUnsafe();
            }
        }
    }

    public void SetKey(string keyName, bool pressed)
    {
        lock (_sync)
        {
            _machine.SetKey(keyName, pressed);
        }
    }

    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed)
    {
        lock (_sync)
        {
            return _machine.SetPcKey(key, modifiers, pressed);
        }
    }

    public void ReleaseAllKeys()
    {
        lock (_sync)
        {
            _machine.ReleaseAllKeys();
        }
    }

    private void ApplyInputsUnsafe()
    {
        for (int i = 0; i < 2; i++)
        {
            var combined = _remoteButtons[i] | _gamepadButtons[i];
            _machine.SetJoystick(i + 1, combined);
        }
    }

    public int ReadAudioSamples(Span<short> destination)
    {
        lock (_sync)
        {
            int read = _machine.ReadSamples(destination);
            if (_wavRecorder.IsRecording && read > 0)
            {
                _wavRecorder.WriteSamples(destination[..read]);
            }
            return read;
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            List<CpuRegisterSnapshot> snapshots = new(RegisterNames.Length);
            foreach (string name in RegisterNames)
            {
                int bits = name is "I" or "R" ? 8 : name is "IFF1" or "IFF2" ? 1 : name == "IM" ? 2 : 16;
                snapshots.Add(new CpuRegisterSnapshot(name, unchecked((uint)_machine.Cpu.GetRegister(name)), bits));
            }
            return snapshots;
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        byte[] buffer = new byte[length];
        lock (_sync)
        {
            for (int i = 0; i < length; i++)
            {
                buffer[i] = _machine.Bus.Read((ushort)(address + i));
            }
        }
        return buffer;
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        if (instructionCount == 0)
        {
            return string.Empty;
        }

        lock (_sync)
        {
            return DisassemblerZ80.Disassemble(addr => _machine.Bus.Read(addr), (ushort)address, instructionCount);
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            if (!_breakpoints.Add(address))
            {
                _breakpoints.Remove(address);
                return false;
            }
            return true;
        }
    }

    public void ClearBreakpoints()
    {
        lock (_sync)
        {
            _breakpoints.Clear();
        }
    }

    public IReadOnlyList<uint> GetBreakpoints()
    {
        lock (_sync)
        {
            return _breakpoints.ToArray();
        }
    }

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate, 1);
    public string? StopWavRecording() => _wavRecorder.Stop();

    private static SordM5Machine CreateMachine(string profile, byte[]? cartridgeRom = null)
    {
        SordM5Machine machine = SordM5Machine.Create(
            biosRom: TryLoadLocalRom("bios.rom"),
            cartridgeRom: cartridgeRom,
            profile: profile);
        if (TryLoadLocalRom("fd5.rom") is { } fd5Rom)
            machine.Bus.AttachFd5(fd5Rom);
        return machine;
    }

    private static byte[]? TryLoadLocalRom(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", "sordm5", fileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public event Action? StateChanged;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _printerHost.Changed -= OnPrinterChanged;
        SerialSocket.Serve(null);
        _printerHost.Dispose();
        MediaLocks.Unregister(this);
        _wavRecorder.Dispose();
    }
}
