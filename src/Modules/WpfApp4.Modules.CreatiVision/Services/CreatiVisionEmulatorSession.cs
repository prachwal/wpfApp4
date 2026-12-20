using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Machines.CreatiVision;
using WpfApp4.Services;

namespace WpfApp4.Modules.CreatiVision.Services;

public sealed record CreatiVisionSaveState(
    int Version,
    long TotalCycles,
    CreatiVisionSnapshot Machine,
    string? CartridgePath,
    byte[]? CartridgeImage);

public sealed class CreatiVisionEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int FrameRate = 60;

    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly JoystickButtons[] _remoteButtons = new JoystickButtons[2];
    private readonly JoystickButtons[] _gamepadButtons = new JoystickButtons[2];

    private CreatiVisionMachine _machine;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private long _frameVersion;
    private bool _disposed;
    private string _currentProfile = CreatiVisionMachine.ProfileCreatiVision;

    public CreatiVisionEmulatorSession(ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        Profiles = [new(CreatiVisionMachine.ProfileCreatiVision, "VTech CreatiVision")];
        _machine = CreateMachine();
        MediaLocks.Register(this);
    }

    public int FrameWidth => Tms9918a.FrameWidth;
    public int FrameHeight => Tms9918a.FrameHeight;
    public int FramesPerSecond => FrameRate;
    public int ClockHz => CreatiVisionBus.ClockHz;
    public string CpuArchitecture => "MOS 6502";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => Mos6502Monitor.Instance;
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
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
                return _cartridgePath is null ? [] : [new("cartridge", _cartridgePath, false)];
            }
        }
    }

    public bool SelectProfile(string profileId) => true;

    public void PowerCycle()
    {
        lock (_sync)
        {
            _machine = CreateMachine(_cartridgeImage);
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
        JoystickButtons gamepad = HostGamepad?.Invoke() ?? JoystickButtons.None;
        lock (_sync)
        {
            _gamepadButtons[0] = gamepad;
            ApplyInputsUnsafe();
            BreakpointHit = false;

            if (_breakpoints.Count == 0)
            {
                _ = _machine.Machine.Run(CreatiVisionBus.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < CreatiVisionBus.CyclesPerFrame)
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
            var state = new CreatiVisionSaveState(
                SaveStateVersion,
                TotalCycles,
                _machine.Capture(),
                _cartridgePath,
                _cartridgeImage);
            return JsonSerializer.SerializeToUtf8Bytes(state);
        }
    }

    public void LoadState(byte[] data)
    {
        lock (_sync)
        {
            var state = JsonSerializer.Deserialize<CreatiVisionSaveState>(data);
            if (state is not null && state.Version == SaveStateVersion)
            {
                _cartridgePath = state.CartridgePath;
                _cartridgeImage = state.CartridgeImage;
                _machine = CreateMachine(_cartridgeImage);
                _machine.Restore(state.Machine);
                ApplyInputsUnsafe();
                _frameVersion++;
                BreakpointHit = false;
            }
        }
    }

    public bool InsertCartridge(string filePath)
    {
        try
        {
            byte[] rom = File.ReadAllBytes(filePath);
            lock (_sync)
            {
                _cartridgeImage = rom;
                _cartridgePath = filePath;
                _machine = CreateMachine(_cartridgeImage);
                ApplyInputsUnsafe();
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
            _machine = CreateMachine();
            ApplyInputsUnsafe();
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

    public static void SetKey(string keyName, bool pressed) { }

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
            return _machine.ReadSamples(destination);
        }
    }

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, _machine.SampleRate);
    public string StopWavRecording() => _wavRecorder.Stop() ?? string.Empty;

    private static CreatiVisionMachine CreateMachine(byte[]? cartridgeRom = null) =>
        CreatiVisionMachine.Create(
            biosRom: TryLoadLocalRom("bios.rom"),
            cartridgeRom: cartridgeRom);

    private static byte[]? TryLoadLocalRom(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", "creativision", fileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            var snap = _machine.Cpu;
            return
            [
                new("PC", snap.ProgramCounter, 16),
                new("A", (uint)snap.GetRegister("A"), 8),
                new("X", (uint)snap.GetRegister("X"), 8),
                new("Y", (uint)snap.GetRegister("Y"), 8),
                new("S", (uint)snap.GetRegister("SP"), 8),
                new("P", (uint)snap.GetRegister("P"), 8)
            ];
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        lock (_sync)
        {
            byte[] buf = new byte[length];
            for (int i = 0; i < length; i++)
            {
                buf[i] = _machine.Bus.Read((ushort)(address + i));
            }
            return buf;
        }
    }

    public string DisassembleAt(uint address, int instructionCount) => string.Empty;

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            if (!_breakpoints.Remove(address))
            {
                _breakpoints.Add(address);
                return true;
            }

            return false;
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
            return _breakpoints.ToList();
        }
    }

    public event Action? StateChanged;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        MediaLocks.Unregister(this);
        _wavRecorder.Dispose();
    }
}
