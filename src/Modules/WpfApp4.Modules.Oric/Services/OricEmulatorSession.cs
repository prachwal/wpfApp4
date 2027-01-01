using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Oric;
using WpfApp4.Services;

namespace WpfApp4.Modules.Oric.Services;

public sealed record OricSaveState(
    int Version,
    string ProfileId,
    long TotalCycles,
    OricSnapshot Machine,
    string? CartridgePath,
    byte[]? CartridgeImage,
    string? TapePath = null,
    byte[]? TapeData = null);

public sealed partial class OricEmulatorSession : IRasterMachineSession, IMachineDebugSession, IMediaHolder, IWavRecordingSession, IEmulatorProfileSelector, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int FrameRate = OricBus.FrameRate;

    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly JoystickButtons[] _remoteButtons = new JoystickButtons[2];
    private readonly JoystickButtons[] _gamepadButtons = new JoystickButtons[2];
    private readonly string?[] _diskPaths = new string?[4];
    private readonly IDiskImage?[] _disks = new IDiskImage?[4];
    private byte[]? _jasminRom;

    private OricMachine _machine;
    private bool _serialAttached;
    private readonly SerialSocket _serial = new();
    public SerialSocket SerialSocket => _serial;
    public bool SerialAttached { get { lock (_sync) return _machine.Bus.Serial is not null; } }
    public bool JasminAttached { get { lock (_sync) return _jasminRom is not null; } }
    public bool SetJasminAttached(bool attached)
    {
        lock (_sync)
        {
            if (attached == (_jasminRom is not null)) return true;
            if (!attached && (_disks[2] is not null || _disks[3] is not null)) return false;
            byte[]? rom = attached ? TryLoadLocalRom("jasmin.rom") : null;
            if (attached && rom is not { Length: 2048 })
            {
                LastError = "Oric_JasminRomRequired";
                return false;
            }
            _machine.Bus.SetJasminRom(rom);
            _jasminRom = rom;
            LastError = null;
            return true;
        }
    }
    public bool SetSerialAttached(bool attached)
    {
        lock (_sync)
        {
            if ((_machine.Bus.Serial is not null) == attached) return true;
            _serialAttached = attached;
            _machine.Bus.SetSerialAttached(attached);
            _serial.Serve(_machine.Bus.Serial);
            return true;
        }
    }
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private byte[]? _tapeData;
    private string? _tapePath;
    private long _frameVersion;
    private bool _disposed;
    private string _currentProfile = OricMachine.ProfileAtmos;

    public OricEmulatorSession(ILocalizationService localization)
    {
        _printerHost = new(PrinterTransport.Centronics, (_, capture) => _printerCapture = capture);
        _printerHost.Changed += OnPrinterChanged;
        _ = _printerHost.SetPrinter("fx80");
        ArgumentNullException.ThrowIfNull(localization);
        Profiles =
        [
            new(OricMachine.ProfileAtmos, localization.GetString("Oric_ProfileAtmos")),
            new(OricMachine.ProfileOric1, localization.GetString("Oric_ProfileOric1"))
        ];
        _machine = CreateMachine(_currentProfile, _cartridgeImage);
        MediaLocks.Register(this);
    }

    public int FrameWidth => OricUla.FrameWidth;
    public int FrameHeight => OricUla.FrameHeight;
    public int FramesPerSecond => FrameRate;
    public int ClockHz => OricBus.ClockHz;
    public string CpuArchitecture => "MOS 6502";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => Mos6502Monitor.Instance;
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }
    internal JoystickButtons GetJoystickButtons(int port) { lock (_sync) return port is 1 or 2 ? (_remoteButtons[port - 1] | _gamepadButtons[port - 1]) : JoystickButtons.None; }
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public IReadOnlyList<RomFileSpec> SystemRomFiles(string profileId) =>
        [new("system", profileId == OricMachine.ProfileOric1
            ? ["oric/oric1.rom", "oric/basic10.rom", "oric/oric-1.rom", "oric/system.rom"]
            : ["oric/atmos.rom", "oric/basic11b.rom", "oric/basic11.rom", "oric/oric-atmos.rom", "oric/system.rom"])];
    public IReadOnlyList<string> AvailableProfileIds { get; } = [OricMachine.ProfileAtmos, OricMachine.ProfileOric1];
    public string SelectedProfileId { get { lock (_sync) return _currentProfile; } }
    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgeImage is not null; } }
    public string? CartridgePath { get { lock (_sync) return _cartridgePath; } }
    private string? CurrentDiskPath(int driveIndex) => _disks[driveIndex] switch
    {
        RawDiskImage raw => raw.FilePath,
        OricDiskImage oric => oric.FilePath ?? _diskPaths[driveIndex],
        _ => _diskPaths[driveIndex]
    };
    public string? DiskPath(int driveIndex) { lock (_sync) return driveIndex is >= 0 and < 4 ? CurrentDiskPath(driveIndex) : null; }
    public bool IsDiskWritable(int driveIndex) { lock (_sync) return driveIndex is >= 0 and < 4 && _disks[driveIndex]?.IsWritable == true; }
    public string? TapePath { get { lock (_sync) return _tapePath; } }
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
                if (_cartridgePath is not null)
                {
                    uses.Add(new("cartridge", _cartridgePath, false));
                }

                if (_tapePath is not null)
                {
                    uses.Add(new("tape", _tapePath, false));
                }

                for (int i = 0; i < _diskPaths.Length; i++)
                {
                    if (CurrentDiskPath(i) is { } diskPath)
                    {
                        uses.Add(new($"drive{i}", diskPath, _disks[i]?.IsWritable ?? false));
                    }
                }

                return uses;
            }
        }
    }

    public bool SelectProfile(string profileId)
    {
        string? normalized = profileId switch
        {
            _ when string.Equals(profileId, OricMachine.ProfileAtmos, StringComparison.OrdinalIgnoreCase) => OricMachine.ProfileAtmos,
            _ when string.Equals(profileId, OricMachine.ProfileOric1, StringComparison.OrdinalIgnoreCase) => OricMachine.ProfileOric1,
            _ => null
        };
        if (normalized is null)
        {
            return false;
        }

        lock (_sync)
        {
            _currentProfile = normalized;
            _machine = CreateMachine(_currentProfile, _cartridgeImage);
            ReattachMediaUnsafe();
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
            _machine = CreateMachine(_currentProfile, _cartridgeImage);
            ReattachMediaUnsafe();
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
            _serial.Serve(_machine.Bus.Serial);
            _gamepadButtons[0] = pad1;
            _gamepadButtons[1] = pad2;
            ApplyInputsUnsafe();
            BreakpointHit = false;

            if (_breakpoints.Count == 0)
            {
                _ = _machine.Machine.Run(OricBus.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < OricBus.CyclesPerFrame)
                {
                    long step = _machine.Machine.RunInstruction();
                    if (step <= 0)
                    {
                        break;
                    }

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
            _serial.Serve(_machine.Bus.Serial);
            _ = _machine.Machine.RunInstruction();
            _frameVersion++;
        }
    }

    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            return _machine.TypeText(text);
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            return _machine.ReadScreenText();
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        lock (_sync)
        {
            long currentVersion = _frameVersion;
            if (currentVersion == lastVersion)
            {
                return false;
            }

            _ = _machine.CopyFrameTo(bgra);
            lastVersion = currentVersion;
            return true;
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            OricSaveState state = new(
                SaveStateVersion,
                _currentProfile,
                TotalCycles,
                _machine.Capture(),
                _cartridgePath,
                _cartridgeImage is null ? null : (byte[])_cartridgeImage.Clone(),
                _tapePath,
                _tapeData is null ? null : (byte[])_tapeData.Clone());
            return JsonSerializer.SerializeToUtf8Bytes(state);
        }
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            OricSaveState? state = JsonSerializer.Deserialize<OricSaveState>(data);
            if (state is { Version: SaveStateVersion, Machine: not null })
            {
                string profile = string.Equals(state.ProfileId, OricMachine.ProfileOric1, StringComparison.OrdinalIgnoreCase)
                    ? OricMachine.ProfileOric1
                    : OricMachine.ProfileAtmos;

                lock (MediaLocks.Sync)
                lock (_sync)
                {
                    if (state.CartridgePath is not null)
                    {
                        MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
                    }
                    if (state.TapePath is not null) MediaLocks.Claim(this, "tape", state.TapePath, false);

                    _currentProfile = profile;
                    _cartridgePath = state.CartridgePath;
                    _cartridgeImage = state.CartridgeImage;
                    _tapePath = state.TapePath;
                    _tapeData = state.TapeData;
                    _machine = CreateMachine(_currentProfile, _cartridgeImage);
                    _serialAttached = state.Machine.Bus.Serial is not null;
                    _jasminRom = state.Machine.Bus.JasminRom;
                    ReattachMediaUnsafe();
                    _machine.Restore(state.Machine);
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
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
            {
                return false;
            }

            byte[] data = File.ReadAllBytes(fullPath);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "cartridge", fullPath, false);
                _cartridgeImage = data;
                _cartridgePath = fullPath;
                _machine = CreateMachine(_currentProfile, data);
                ReattachMediaUnsafe();
                ApplyInputsUnsafe();
                LastError = null;
                _frameVersion++;
                BreakpointHit = false;
            }

            StateChanged?.Invoke();
            return true;
        }
        catch (MediaInUseException)
        {
            LastError = MediaInUseException.MessageKey;
            return false;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public bool EjectCartridge()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _cartridgeImage = null;
            _cartridgePath = null;
            _machine = CreateMachine(_currentProfile, null);
            ReattachMediaUnsafe();
            ApplyInputsUnsafe();
            LastError = null;
            _frameVersion++;
            BreakpointHit = false;
        }

        StateChanged?.Invoke();
        return true;
    }

    public bool InsertDisk(string path, int driveIndex = 0)
    {
        if (driveIndex is < 0 or > 3 || (driveIndex > 1 && !JasminAttached) || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
            {
                return false;
            }

            IDiskImage image = OricDiskImage.Open(fullPath, writable: true);

            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, $"drive{driveIndex}", fullPath, image.IsWritable);
                _disks[driveIndex] = image;
                _diskPaths[driveIndex] = fullPath;
                _machine.InsertDisk(driveIndex, image);
                LastError = null;
            }

            StateChanged?.Invoke();
            return true;
        }
        catch (MediaInUseException)
        {
            LastError = MediaInUseException.MessageKey;
            return false;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        if (driveIndex is < 0 or > 3)
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _disks[driveIndex] = null;
            _diskPaths[driveIndex] = null;
            _machine.EjectDisk(driveIndex);
            LastError = null;
        }

        StateChanged?.Invoke();
        return true;
    }

    public bool LoadTape(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
            {
                return false;
            }

            byte[] data = File.ReadAllBytes(fullPath);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "tape", fullPath, false);
                if (!_machine.LoadTape(data))
                {
                    LastError = "Invalid Oric TAP file.";
                    return false;
                }

                _tapeData = data;
                _tapePath = fullPath;
                LastError = null;
                _frameVersion++;
            }

            StateChanged?.Invoke();
            return true;
        }
        catch (MediaInUseException)
        {
            LastError = MediaInUseException.MessageKey;
            return false;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public bool TapeControl(string action)
    {
        lock (_sync)
        {
            return _machine.TapeControl(action);
        }
    }

    public bool SaveTape(string filePath)
    {
        lock (_sync)
        {
            if (!_machine.Bus.TapeRecorder.HasSignal) return false;
            return TapeWaveFile.Save(filePath, _machine.Bus.TapeRecorder.ToWave(ClockHz));
        }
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

    private void ApplyInputsUnsafe()
    {
        for (int i = 0; i < 2; i++)
        {
            JoystickButtons combined = _remoteButtons[i] | _gamepadButtons[i];
            _machine.SetJoystick(i + 1, combined);
        }
    }

    private void ReattachMediaUnsafe()
    {
        if (_serialAttached) _machine.Bus.SetSerialAttached(true);
        if (_jasminRom is not null) _machine.Bus.SetJasminRom(_jasminRom);
        for (int i = 0; i < _disks.Length; i++)
        {
            if (_disks[i] is { } disk)
            {
                _machine.InsertDisk(i, disk);
            }
        }

        if (_tapeData is not null)
        {
            _ = _machine.LoadTape(_tapeData);
        }
    }

    private OricMachine CreateMachine(string profile, byte[]? customRom)
    {
        byte[]? rom = customRom is { Length: > OricBus.MicrodiscEpromSize }
            ? customRom
            : (string.Equals(profile, OricMachine.ProfileOric1, StringComparison.OrdinalIgnoreCase)
                ? TryLoadLocalRom("oric1.rom") ?? TryLoadLocalRom("basic10.rom") ?? TryLoadLocalRom("oric-1.rom") ?? TryLoadLocalRom("system.rom")
                : TryLoadLocalRom("atmos.rom") ?? TryLoadLocalRom("basic11b.rom") ?? TryLoadLocalRom("basic11.rom") ?? TryLoadLocalRom("oric-atmos.rom") ?? TryLoadLocalRom("system.rom"));

        byte[]? microdiscEprom = customRom is { Length: > 0 and <= OricBus.MicrodiscEpromSize }
            ? customRom
            : TryLoadLocalRom("microdis.rom") ?? TryLoadLocalRom("microdisc.rom");

        OricMachine machine = OricMachine.Create(rom: rom, microdiscEprom: microdiscEprom, profile: profile);
        machine.Bus.PrinterByte = value => _printerCapture?.Add(value);
        return machine;
    }

    private static byte[]? TryLoadLocalRom(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", "oric", fileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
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
            IReadOnlyList<RegisterValue> regs = _machine.Cpu.Registers;
            List<CpuRegisterSnapshot> snapshots = new(regs.Count);
            foreach (RegisterValue r in regs)
            {
                snapshots.Add(new CpuRegisterSnapshot(r.Name, unchecked((uint)r.Value), r.Bits));
            }
            return snapshots;
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length == 0)
        {
            return [];
        }

        byte[] buffer = new byte[length];
        lock (_sync)
        {
            for (int i = 0; i < length; i++)
            {
                buffer[i] = _machine.Bus.Peek(unchecked((ushort)(address + i)));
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
            HashSet<ushort> bps = [.. _breakpoints.Select(static bp => (ushort)bp)];
            return Disassembler6502.Disassemble(
                (ushort)address,
                instructionCount,
                _machine.Bus.Peek,
                (ushort)_machine.Machine.Cpu.ProgramCounter,
                bps);
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        if (address > 0xFFFF)
        {
            return false;
        }

        lock (_sync)
        {
            if (!_breakpoints.Add(address))
            {
                _ = _breakpoints.Remove(address);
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
            return [.. _breakpoints.Order()];
        }
    }

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate, 1);
    public string? StopWavRecording() => _wavRecorder.Stop();

    public event Action? StateChanged;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            MediaLocks.Unregister(this);
            _disposed = true;
        }

        _printerHost.Changed -= OnPrinterChanged;
        _printerHost.Dispose();
        _wavRecorder.Dispose();
    }
}
