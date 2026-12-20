using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Machines.SordM5;
using WpfApp4.Services;

namespace WpfApp4.Modules.SordM5.Services;

public sealed record SordM5SaveState(
    int Version,
    long TotalCycles,
    SordM5Snapshot Machine,
    string? CartridgePath,
    byte[]? CartridgeImage);

public sealed class SordM5EmulatorSession : IRasterMachineSession, IMachineDebugSession, IMediaHolder, IWavRecordingSession, IEmulatorProfileSelector, IDisposable, IMatrixKeyboard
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
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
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
                return _cartridgePath is null ? [] : [new("cartridge", _cartridgePath, false)];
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
            _machine = CreateMachine(_currentProfile, _cartridgeImage);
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
                _cartridgeImage);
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
                lock (_sync)
                {
                    _cartridgePath = state.CartridgePath;
                    _cartridgeImage = state.CartridgeImage;
                    _machine = CreateMachine(_currentProfile, _cartridgeImage);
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
        try
        {
            if (!File.Exists(path)) return false;
            byte[] data = File.ReadAllBytes(path);
            lock (_sync)
            {
                _cartridgeImage = data;
                _cartridgePath = path;
                _machine = CreateMachine(_currentProfile, data);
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

    private static SordM5Machine CreateMachine(string profile, byte[]? cartridgeRom = null) =>
        SordM5Machine.Create(
            biosRom: TryLoadLocalRom("bios.rom"),
            cartridgeRom: cartridgeRom,
            profile: profile);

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
        MediaLocks.Unregister(this);
        _wavRecorder.Dispose();
    }
}
