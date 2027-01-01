using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Mtx;
using WpfApp4.Services;

namespace WpfApp4.Modules.Mtx.Services;

public sealed record MtxSaveState(
    int Version,
    long TotalCycles,
    MtxSnapshot Machine,
    string? CartridgePath,
    byte[]? CartridgeImage,
    string? TapePath = null,
    byte[]? TapeImage = null,
    bool TapeCas = false,
    string?[]? DiskPaths = null, MtxDiskState?[]? DiskStates = null);

public sealed partial class MtxEmulatorSession : IRasterMachineSession, IMachineDebugSession, IMediaHolder, IWavRecordingSession, IEmulatorProfileSelector, IDisposable, IMatrixKeyboard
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
    private readonly ILocalizationService _localization;
    private readonly ILogger<MtxEmulatorSession> _logger;
    private readonly HashSet<uint> _breakpoints = [];
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly JoystickButtons[] _remoteButtons = new JoystickButtons[2];
    private readonly JoystickButtons[] _gamepadButtons = new JoystickButtons[2];

    private MtxMachine _machine;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private MtxTape? _tape;
    private byte[]? _tapeImage;
    private string? _tapePath;
    private bool _tapeCas;
    private readonly SerialSocket _serial = new();
    private readonly SerialSocket _serialB = new();
    public SerialSocket SerialSocket => _serial;
    public SerialSocket SerialSocketB => _serialB;
    public string? TapePath { get { lock (_sync) return _tapePath; } }
    private long _frameVersion;
    private bool _disposed;
    private string _currentProfile = MtxMachine.ProfileMtx512;
    private bool _communicationsAttached = true;
    private bool _fdxAttached;
    private byte[]? _fdxBootRom;

    public MtxEmulatorSession(ILocalizationService localization, ILogger<MtxEmulatorSession>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _localization = localization;
        _logger = logger ?? NullLogger<MtxEmulatorSession>.Instance;
        _printerHost = new PrinterHost(PrinterTransport.Centronics, (_, capture) => _printCapture = capture);
        Profiles =
        [
            new(MtxMachine.ProfileMtx512, "MTX512"),
            new(MtxMachine.ProfileMtx500, "MTX500")
        ];
        _machine = CreateMachine(_currentProfile);
        MediaLocks.Register(this);
    }

    public int FrameWidth { get { lock (_sync) return _machine.FrameSize.Width; } }
    public int FrameHeight { get { lock (_sync) return _machine.FrameSize.Height; } }
    public int FramesPerSecond => FrameRate;
    public int ClockHz => MtxBus.ClockHz;
    public string CpuArchitecture => "Zilog Z80";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => Z80Monitor.Instance;
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }
    internal JoystickButtons GetJoystickButtons(int port) { lock (_sync) return port is 1 or 2 ? (_remoteButtons[port - 1] | _gamepadButtons[port - 1]) : JoystickButtons.None; }
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public IReadOnlyList<RomFileSpec> SystemRomFiles(string profileId) =>
        [new("os", ["mtx/os.rom"]), new("paged", ["mtx/paged.rom"])];
    public IReadOnlyList<string> AvailableProfileIds { get; } = [MtxMachine.ProfileMtx512, MtxMachine.ProfileMtx500];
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
                for (int i = 0; i < _diskPaths.Length; i++)
                    if (_diskPaths[i] is { } path) uses.Add(new($"drive{i}", path, _disks[i]?.IsWritable == true));
                if (_hdxPath is not null) uses.Add(new(HardDiskSlot, _hdxPath, _hdxWritable));
                return uses;
            }
        }
    }

    public bool SelectProfile(string profileId)
    {
        string? normalized = profileId switch
        {
            _ when string.Equals(profileId, MtxMachine.ProfileMtx512, StringComparison.OrdinalIgnoreCase) => MtxMachine.ProfileMtx512,
            _ when string.Equals(profileId, MtxMachine.ProfileMtx500, StringComparison.OrdinalIgnoreCase) => MtxMachine.ProfileMtx500,
            _ => null
        };
        if (normalized is null)
        {
            return false;
        }

        lock (_sync)
        {
            if (_fdxAttached && normalized == MtxMachine.ProfileMtx500) return false;
            _currentProfile = normalized;
            _machine = CreateMachine(_currentProfile, _cartridgeImage);
            AttachPeripherals(_machine);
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
            AttachPeripherals(_machine);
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
                _ = _machine.Machine.Run(MtxBus.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < MtxBus.CyclesPerFrame)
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
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync) return _machine.Bus.TypeText(text);
    }
    public string ReadScreenText() { lock (_sync) return _machine.Bus.ReadFdxText(); }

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
            var state = new MtxSaveState(
                SaveStateVersion,
                TotalCycles,
                _machine.Capture(),
                _cartridgePath,
                _cartridgeImage, _tapePath, _tapeImage, _tapeCas, (string?[])_diskPaths.Clone(),
                _disks.Select(disk => disk?.Capture()).ToArray());
            return JsonSerializer.SerializeToUtf8Bytes(state);
        }
    }

    public void LoadState(byte[] data)
    {
        try
        {
            var state = JsonSerializer.Deserialize<MtxSaveState>(data);
            if (state is not null)
            {
                lock (MediaLocks.Sync)
                lock (_sync)
                {
                    if (_hdxImage is not null && state.Machine.Bus.Fdx is null)
                    {
                        LastError = _localization.GetString("Mtx_HdxEjectFirst");
                        return;
                    }
                    if (state.TapePath is not null) MediaLocks.Claim(this, "tape", state.TapePath, false);
                    if (state.CartridgePath is not null) MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
                    _cartridgePath = state.CartridgePath;
                    _cartridgeImage = state.CartridgeImage;
                    _tapePath = state.TapePath;
                    _tapeImage = state.TapeImage;
                    _tapeCas = state.TapeCas;
                    _tape = _tapeImage is null ? null : new MtxTape(_tapeImage, _tapeCas,
                        string.Equals(Path.GetExtension(_tapePath), ".wav", StringComparison.OrdinalIgnoreCase));
                    _fdxAttached = state.Machine.Bus.Fdx is not null;
                    _communicationsAttached = state.Machine.Bus.CommunicationsAttached;
                    _fdxBootRom = state.Machine.Bus.FdxBootRom;
                    _machine = CreateMachine(_currentProfile, _cartridgeImage);
                    for (int i = 0; i < _disks.Length; i++)
                    {
                        _disks[i] = null; _diskPaths[i] = null;
                        if (state.DiskPaths is { } paths && i < paths.Length && paths[i] is { } path &&
                            !InsertDisk(path, i, state.DiskStates is { } disks && i < disks.Length ? disks[i] : null))
                            throw new IOException(LastError ?? "Unable to restore SDX disk.");
                    }
                    AttachPeripherals(_machine);
                    _machine.Restore(state.Machine);
                    RestoreFdxDriveConfigurations();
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
                _cartridgeImage = data;
                _cartridgePath = path;
                _machine = CreateMachine(_currentProfile, data);
                AttachPeripherals(_machine);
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
            _machine = CreateMachine(_currentProfile);
            AttachPeripherals(_machine);
            ApplyInputsUnsafe();
            LastError = null;
            _frameVersion++;
            BreakpointHit = false;
        }
        StateChanged?.Invoke();
        return true;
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

    private MtxMachine CreateMachine(string profile, byte[]? cartridgeRom = null)
    {
        MtxMachine machine = MtxMachine.Create(
            osRom: TryLoadLocalRom("os.rom"),
            pagedRom: TryLoadLocalRom("paged.rom"),
            cartridgeRom: cartridgeRom,
            profile: profile);
        machine.Bus.SetCommunicationsAttached(_communicationsAttached);
        if (_fdxAttached)
        {
            machine.Bus.SetFdxAttached(true, _fdxBootRom);
            ConfigureFdxDrives(machine);
        }
        else machine.Bus.SetSdxRom(TryLoadLocalRom("sdx.rom"));
        machine.Bus.PrinterByte += value => _printCapture?.Add(value);
        machine.Bus.PrinterReady = () => _printCapture is not null;
        return machine;
    }

    private static byte[]? TryLoadLocalRom(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", "mtx", fileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public event Action? StateChanged;

    public void Dispose()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            SaveHardDiskOrBeside();
            MediaLocks.Unregister(this);
        }
        _wavRecorder.Dispose();
        _printerHost.Dispose();
    }
}
