using System.IO;
using System.Text.Json;
using System.Windows.Input;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Einstein;
using WpfApp4.Services;

namespace WpfApp4.Modules.Einstein.Services;

public sealed record EinsteinSaveState(
    int Version,
    long TotalCycles,
    EinsteinSnapshot Machine,
    string? DiskPath,
    byte[]? DiskImage,
    string? CartridgePath = null,
    byte[]? CartridgeImage = null,
    string? ProfileId = null,
    string? TapePath = null,
    byte[]? TapeData = null);

public sealed partial class EinsteinEmulatorSession : IRasterMachineSession, IMachineDebugSession, IMediaHolder, IWavRecordingSession, IEmulatorProfileSelector, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int FrameRate = 50;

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

    private EinsteinMachine _machine;
    private byte[]? _diskImage;
    private string? _diskPath;
    private string? _tapePath;
    private byte[]? _tapeData;
    private long _frameVersion;
    private bool _disposed;
    private string _currentProfile = EinsteinMachine.ProfileEinstein;

    public EinsteinEmulatorSession(ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _printerHost = new PrinterHost(PrinterTransport.Centronics, (_, capture) => _printCapture = capture);
        Profiles =
        [
            new(EinsteinMachine.ProfileEinstein, "Tatung Einstein TC01 64K"),
            new(EinsteinMachine.ProfileEinstein256, "Tatung Einstein 256K")
        ];
        _machine = CreateMachine(_currentProfile);
        MediaLocks.Register(this);
    }

    public int FrameWidth => Tms9918a.FrameWidth;
    public int FrameHeight => Tms9918a.FrameHeight;
    public int FramesPerSecond => FrameRate;
    public int ClockHz => EinsteinBus.ClockHz;
    public string CpuArchitecture => "Zilog Z80";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => Z80Monitor.Instance;
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }
    internal JoystickButtons GetJoystickButtons(int port) { lock (_sync) return port is 1 or 2 ? (_remoteButtons[port - 1] | _gamepadButtons[port - 1]) : JoystickButtons.None; }
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("bios", ["einstein/bios.rom"])];
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public IReadOnlyList<string> AvailableProfileIds { get; } = [EinsteinMachine.ProfileEinstein, EinsteinMachine.ProfileEinstein256];
    public string SelectedProfileId => _currentProfile;
    public string? DiskPath(int driveIndex) { lock (_sync) return driveIndex == 0 ? _diskPath : null; }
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
                List<MediaUse> media = [];
                if (_diskPath is not null) media.Add(new("disk", _diskPath, false));
                if (_tapePath is not null) media.Add(new("tape", _tapePath, false));
                return media;
            }
        }
    }

    public bool SelectProfile(string profileId)
    {
        string? normalized = profileId switch
        {
            _ when string.Equals(profileId, EinsteinMachine.ProfileEinstein, StringComparison.OrdinalIgnoreCase) => EinsteinMachine.ProfileEinstein,
            _ when string.Equals(profileId, EinsteinMachine.ProfileEinstein256, StringComparison.OrdinalIgnoreCase) => EinsteinMachine.ProfileEinstein256,
            _ => null
        };
        if (normalized is null) return false;

        lock (_sync)
        {
            _currentProfile = normalized;
            if (normalized != EinsteinMachine.ProfileEinstein256)
            {
                _tapePath = null;
                _tapeData = null;
            }
            _machine = CreateMachine(_currentProfile, _diskImage);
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
            _machine = CreateMachine(_currentProfile, _diskImage);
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
            ServeSerialUnsafe();
            _gamepadButtons[0] = pad1;
            _gamepadButtons[1] = pad2;
            ApplyInputsUnsafe();
            BreakpointHit = false;

            if (_breakpoints.Count == 0)
            {
                _ = _machine.Machine.Run(EinsteinBus.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < EinsteinBus.CyclesPerFrame)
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
            _machine.Machine.RunInstruction();
            _frameVersion++;
        }
    }

    public bool TypeText(string text)
    {
        lock (_sync) return _machine.Bus.TypeText(text);
    }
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
            var state = new EinsteinSaveState(
                SaveStateVersion,
                TotalCycles,
                _machine.Capture(),
                _diskPath,
                _diskImage,
                ProfileId: _currentProfile, TapePath: _tapePath, TapeData: _tapeData);
            return JsonSerializer.SerializeToUtf8Bytes(state);
        }
    }

    public void LoadState(byte[] data)
    {
        try
        {
            var state = JsonSerializer.Deserialize<EinsteinSaveState>(data);
            if (state is not null)
            {
                lock (MediaLocks.Sync)
                lock (_sync)
                {
                    if (state.TapePath is not null) MediaLocks.Claim(this, "tape", state.TapePath, false);
                    _diskPath = state.DiskPath ?? state.CartridgePath;
                    _diskImage = state.DiskImage ?? state.CartridgeImage;
                    if (state.ProfileId is EinsteinMachine.ProfileEinstein or EinsteinMachine.ProfileEinstein256)
                        _currentProfile = state.ProfileId;
                    _tapePath = state.TapePath;
                    _tapeData = state.TapeData;
                    _machine = CreateMachine(_currentProfile, _diskImage);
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

    public bool InsertDisk(string path, int driveIndex)
    {
        if (driveIndex != 0) return false;
        try
        {
            if (!File.Exists(path)) return false;
            string fullPath = Path.GetFullPath(path);
            byte[] data = File.ReadAllBytes(fullPath);
            _ = DskImage.Load(data, writable: false);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "disk", fullPath, false);
                _diskImage = data;
                _diskPath = fullPath;
                _machine.Bus.InsertDisk(data);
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

    public bool EjectDisk(int driveIndex)
    {
        if (driveIndex != 0) return false;
        lock (_sync)
        {
            _diskImage = null;
            _diskPath = null;
            _machine.Bus.EjectDisk();
            ApplyInputsUnsafe();
            LastError = null;
            _frameVersion++;
            BreakpointHit = false;
        }
        StateChanged?.Invoke();
        return true;
    }

    public void SetJoystickButton(int port, JoystickButtons buttons, bool remote)
    {
        lock (_sync)
        {
            if (port is 1 or 2)
            {
                if (remote) _remoteButtons[port - 1] = buttons;
                else _gamepadButtons[port - 1] = buttons;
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
        if (instructionCount == 0) return string.Empty;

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

    private EinsteinMachine CreateMachine(string profile, byte[]? diskData = null)
    {
        EinsteinMachine machine = EinsteinMachine.Create(
            biosRom: TryLoadLocalRom("bios.rom"),
            diskData: diskData,
            profile: profile);
        machine.Bus.PrinterByte += value => _printCapture?.Add(value);
        machine.Bus.PrinterReady = () => _printCapture is not null;
        if (_tapeData is not null) _ = machine.LoadTape(_tapeData);
        return machine;
    }

    private static byte[]? TryLoadLocalRom(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", "einstein", fileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public event Action? StateChanged;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        MediaLocks.Unregister(this);
        _wavRecorder.Dispose();
        _printerHost.Dispose();
    }
}
