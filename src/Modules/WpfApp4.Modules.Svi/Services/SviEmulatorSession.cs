using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Machines.Svi;
using WpfApp4.Services;

namespace WpfApp4.Modules.Svi.Services;

public sealed record SviSaveState(
    int Version,
    long TotalCycles,
    SviSnapshot Machine,
    string? CartridgePath,
    byte[]? CartridgeImage,
    string? TapePath = null,
    SviDiskState?[]? Disks = null);

public sealed partial class SviEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable, IMatrixKeyboard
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
    private readonly JoystickButtons[] _keyboardButtons = new JoystickButtons[2];
    private readonly JoystickButtons[] _gamepadButtons = new JoystickButtons[2];

    private SviMachine _machine;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private long _frameVersion;
    private bool _disposed;
    private string _currentProfile = SviMachine.ProfileSvi328;

    public SviEmulatorSession(ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _printerHost = new(PrinterTransport.Centronics, (_, capture) => _printCapture = capture);
        _ = _printerHost.SetPrinter("fx80");
        Profiles =
        [
            new(SviMachine.ProfileSvi328, "SVI-328"),
            new(SviMachine.ProfileSvi318, "SVI-318")
        ];
        _machine = CreateMachine(_currentProfile);
        ConnectPeripheralsUnsafe();
        MediaLocks.Register(this);
    }

    public int FrameWidth { get { lock (_sync) return _machine.Bus.FrameSize.Width; } }
    public int FrameHeight { get { lock (_sync) return _machine.Bus.FrameSize.Height; } }
    public int FramesPerSecond => FrameRate;
    public int ClockHz => SviBus.ClockHz;
    public string CpuArchitecture => "Zilog Z80";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => Z80Monitor.Instance;
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }
    internal JoystickButtons GetJoystickButtons(int port) { lock (_sync) return port is 1 or 2 ? (_remoteButtons[port - 1] | _keyboardButtons[port - 1] | _gamepadButtons[port - 1]) : JoystickButtons.None; }
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("bios", ["svi/bios.rom"])];
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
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
                List<MediaUse> media = [];
                if (_cartridgePath is not null) media.Add(new("cartridge", _cartridgePath, false));
                if (_tapePath is not null) media.Add(new("tape", _tapePath, false));
                for (int i = 0; i < _disks.Length; i++)
                    if (_disks[i] is { } disk) media.Add(new($"drive{i}", disk.Path, disk.Image.IsWritable));
                return media;
            }
        }
    }

    public bool SelectProfile(string profileId)
    {
        lock (_sync)
        {
            if (string.Equals(profileId, SviMachine.ProfileSvi318, StringComparison.OrdinalIgnoreCase))
            {
                _currentProfile = SviMachine.ProfileSvi318;
            }
            else
            {
                _currentProfile = SviMachine.ProfileSvi328;
            }
            RecreateMachineUnsafe(_cartridgeImage);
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
            RecreateMachineUnsafe(_cartridgeImage);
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
            ConnectPeripheralsUnsafe();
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
            _serial.Serve(_machine.Bus.SerialEnabled ? _machine.Bus.Uart : null);
            _modemSerial.Serve(_machine.Bus.ModemEnabled ? _machine.Bus.Modem.SerialPort : null);
            _gamepadButtons[0] = pad1;
            _gamepadButtons[1] = pad2;
            ApplyInputsUnsafe();
            BreakpointHit = false;

            if (_breakpoints.Count == 0)
            {
                _ = _machine.Machine.Run(SviBus.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < SviBus.CyclesPerFrame)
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
            var state = new SviSaveState(
                SaveStateVersion,
                TotalCycles,
                _machine.Capture(),
                _cartridgePath,
                _cartridgeImage, _tapePath, _disks.Select(d => d is null ? null :
                    new SviDiskState(d.Path, d.Image.ToArray(), d.Image.IsWritable, d.Image.Dirty)).ToArray());
            return JsonSerializer.SerializeToUtf8Bytes(state);
        }
    }

    public void LoadState(byte[] data)
    {
        try
        {
            var state = JsonSerializer.Deserialize<SviSaveState>(data);
            if (state is not null)
            {
                lock (MediaLocks.Sync)
                lock (_sync)
                {
                    if (state.CartridgePath is not null) MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
                    if (state.TapePath is not null) MediaLocks.Claim(this, "tape", state.TapePath, false);
                    RestoreDisksUnsafe(state.Disks);
                    _cartridgePath = state.CartridgePath;
                    _cartridgeImage = state.CartridgeImage;
                    _machine = CreateMachine(_currentProfile, _cartridgeImage);
                    _diskEnabled = state.Machine.Bus.DiskEnabled;
                    _serialEnabled = state.Machine.Bus.SerialEnabled;
                    _modemEnabled = state.Machine.Bus.ModemEnabled;
                    _printerEnabled = state.Machine.Bus.PrinterEnabled;
                    _column80Rom = state.Machine.Bus.Column80?.Font;
                    _column80Selected = state.Machine.Bus.Column80?.Display == true;
                    _tapePath = state.TapePath;
                    ConnectPeripheralsUnsafe();
                    _machine.Restore(state.Machine);
                    _frameVersion++;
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
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "cartridge", Path.GetFullPath(path), false);
                _cartridgeImage = data;
                _cartridgePath = path;
                RecreateMachineUnsafe(data);
                ApplyInputsUnsafe();
                _frameVersion++;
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
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _cartridgeImage = null;
            _cartridgePath = null;
            RecreateMachineUnsafe(null);
            ApplyInputsUnsafe();
            _frameVersion++;
        }
        StateChanged?.Invoke();
        return true;
    }

    public void SetRemoteButtons(int port, JoystickButtons buttons)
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

    private void ApplyInputsUnsafe()
    {
        for (int i = 0; i < 2; i++)
        {
            var combined = _remoteButtons[i] | _keyboardButtons[i] | _gamepadButtons[i];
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
            var regs = _machine.Cpu.Registers;
            var list = new List<CpuRegisterSnapshot>(regs.Count);
            foreach (var r in regs)
            {
                list.Add(new CpuRegisterSnapshot(r.Name, (uint)r.Value, r.Name.Length > 2 ? 16 : 8));
            }
            return list;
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
        lock (_sync)
        {
            return _machine.DisassembleAt((ushort)address, instructionCount);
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

    private static SviMachine CreateMachine(string profile, byte[]? cartridgeRom = null) =>
        SviMachine.Create(
            biosRom: TryLoadLocalRom("bios.rom"),
            cartridgeRom: cartridgeRom,
            profile: profile);

    private static byte[]? TryLoadLocalRom(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", "svi", fileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public event Action? StateChanged;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        MediaLocks.Unregister(this);
        _serial.Serve(null);
        _modemSerial.Serve(null);
        _printerHost.Dispose();
        _wavRecorder.Dispose();
    }
}
