using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Machines.MasterSystem;
using WpfApp4.Services;

namespace WpfApp4.Modules.MasterSystem.Services;

public sealed record SmsSaveState(
    int Version,
    string ProfileId,
    long TotalCycles,
    SmsSnapshot Machine,
    string? CartridgePath,
    byte[]? CartridgeImage);

/// <summary>Thread-safe Sega Master System / Game Gear session used by the raster view and debugger.</summary>
public sealed class SmsEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 16 * 1024 * 1024;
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
    private readonly bool[] _fire2Pressed = new bool[2];
    private SmsMachine _machine;
    private string _selectedProfileId = SmsMachine.SmsProfile;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private bool _pauseOrStartPressed;
    private long _frameVersion;
    private bool _disposed;

    public SmsEmulatorSession(ILocalizationService? localization = null)
    {
        string smsLabel = localization?.GetString("MasterSystem_ProfileSms") ?? "Sega Master System";
        string ggLabel = localization?.GetString("MasterSystem_ProfileGg") ?? "Sega Game Gear";
        Profiles = [new(SmsMachine.SmsProfile, smsLabel), new(SmsMachine.GgProfile, ggLabel)];
        _machine = SmsMachine.Create(_selectedProfileId);
        MediaLocks.Register(this);
    }

    public int FrameWidth { get { lock (_sync) return _machine.FrameSize.Width; } }
    public int FrameHeight { get { lock (_sync) return _machine.FrameSize.Height; } }
    public int FramesPerSecond => FrameRate;
    public int ClockHz => SmsBus.ClockHz;
    public string CpuArchitecture => "Zilog Z80";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => Z80Monitor.Instance;
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }
    internal JoystickButtons GetGamepadButtons(int port) => port is 1 or 2 ? _gamepadButtons[port - 1] : JoystickButtons.None;
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId { get { lock (_sync) return _selectedProfileId; } }
    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgeImage is not null; } }
    public string? CartridgePath { get { lock (_sync) return _cartridgePath; } }
    public string? LastError { get; private set; }
    public int AudioSampleRate { get { lock (_sync) return _machine.Bus.SampleRate; } }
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
        EmulatorProfileInfo? match = Profiles.FirstOrDefault(p => p.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return false;
        }

        lock (_sync)
        {
            _selectedProfileId = match.Id;
            _machine = SmsMachine.Create(_selectedProfileId, _cartridgeImage);
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
        }

        return true;
    }

    public void PowerCycle()
    {
        lock (_sync)
        {
            _machine = SmsMachine.Create(_selectedProfileId, _cartridgeImage);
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
            _gamepadButtons[0] = pad1;
            _gamepadButtons[1] = pad2;
            ApplyInputsUnsafe();
            BreakpointHit = false;

            if (_breakpoints.Count == 0)
            {
                _ = _machine.Machine.Run(SmsBus.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < SmsBus.CyclesPerFrame)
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
            _ = _machine.Machine.RunInstruction();
            _frameVersion++;
        }
    }

    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return false;
    }

    public string ReadScreenText() => string.Empty;

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        lock (_sync)
        {
            (int width, int height) = _machine.FrameSize;
            if (bgra.Length != width * height)
            {
                throw new ArgumentException($"Master System framebuffer must be {width}x{height}.", nameof(bgra));
            }

            if (lastVersion == _frameVersion)
            {
                return false;
            }

            _ = _machine.CopyFrameTo(bgra);
            lastVersion = _frameVersion;
            return true;
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            return JsonSerializer.SerializeToUtf8Bytes(new SmsSaveState(
                SaveStateVersion,
                _selectedProfileId,
                _machine.Machine.TotalCpuCycles,
                _machine.Capture(),
                _cartridgePath,
                _cartridgeImage is null ? null : (byte[])_cartridgeImage.Clone()));
        }
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes)
        {
            throw new InvalidDataException("Master System save state is too large.");
        }

        SmsSaveState? state;
        try
        {
            state = JsonSerializer.Deserialize<SmsSaveState>(data);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Not a Master System save state.", ex);
        }

        if (state is not { Version: SaveStateVersion, Machine: not null } || state.TotalCycles < 0
            || !Profiles.Any(p => p.Id == state.ProfileId)
            || (state.CartridgePath is null) != (state.CartridgeImage is null))
        {
            throw new InvalidDataException("Not a Master System save state.");
        }

        SmsMachine replacement;
        try
        {
            replacement = SmsMachine.Create(state.ProfileId, state.CartridgeImage);
            replacement.Restore(state.Machine);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid Master System save state.", ex);
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (state.CartridgePath is not null)
            {
                MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
            }

            _selectedProfileId = state.ProfileId;
            _machine = replacement;
            _cartridgePath = state.CartridgePath;
            _cartridgeImage = state.CartridgeImage is null ? null : (byte[])state.CartridgeImage.Clone();
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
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
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length == 0)
        {
            return [];
        }

        lock (_sync)
        {
            byte[] result = new byte[length];
            for (int i = 0; i < length; i++)
            {
                result[i] = _machine.Bus.Read(unchecked((ushort)(address + i)));
            }

            return result;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        lock (_sync)
        {
            return instructionCount == 0 ? string.Empty : _machine.DisassembleAt((ushort)address, instructionCount);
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
            if (_breakpoints.Add(address))
            {
                return true;
            }

            _ = _breakpoints.Remove(address);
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
            return [.. _breakpoints.Order()];
        }
    }

    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        string.Join("  ", registers
            .Where(x => x.Name is "PC" or "SP" or "AF" or "BC" or "DE" or "HL")
            .Select(x => $"{x.Name}={x.Value:X4}"));

    public void SetRemoteButtons(int port, JoystickButtons buttons)
    {
        if (port is not (1 or 2))
        {
            return;
        }

        lock (_sync)
        {
            _remoteButtons[port - 1] = buttons;
            ApplyInputsUnsafe();
        }
    }

    public void SetKeyboardButtons(int port, JoystickButtons buttons)
    {
        if (port is not (1 or 2))
        {
            return;
        }

        lock (_sync)
        {
            _keyboardButtons[port - 1] = buttons;
            ApplyInputsUnsafe();
        }
    }

    public void SetFire2(int port, bool pressed)
    {
        if (port is not (1 or 2))
        {
            return;
        }

        lock (_sync)
        {
            _fire2Pressed[port - 1] = pressed;
            ApplyInputsUnsafe();
        }
    }

    public void SetPauseOrStart(bool pressed)
    {
        lock (_sync)
        {
            _pauseOrStartPressed = pressed;
            ApplyInputsUnsafe();
        }
    }

    public bool InsertCartridge(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(filePath);
            string ext = Path.GetExtension(fullPath);
            if (!ext.Equals(".sms", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".gg", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".rom", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".bin", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Use a .sms, .gg, .rom, or .bin Master System / Game Gear ROM image.");
            }

            byte[] image = File.ReadAllBytes(fullPath);
            SmsMachine machine = SmsMachine.Create(_selectedProfileId, image);

            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "cartridge", fullPath, false);
                _machine = machine;
                _cartridgeImage = image;
                _cartridgePath = fullPath;
                ApplyInputsUnsafe();
                LastError = null;
                _frameVersion++;
                BreakpointHit = false;
            }

            return true;
        }
        catch (MediaInUseException)
        {
            LastError = MediaInUseException.MessageKey;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException)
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
            _machine = SmsMachine.Create(_selectedProfileId);
            _cartridgeImage = null;
            _cartridgePath = null;
            ApplyInputsUnsafe();
            LastError = null;
            _frameVersion++;
            BreakpointHit = false;
            return true;
        }
    }

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate, 1);

    public string? StopWavRecording() => _wavRecorder.Stop();

    public int ReadAudioSamples(Span<short> samples)
    {
        lock (_sync)
        {
            int read = _machine.Bus.ReadSamples(samples);
            if (read > 0 && _wavRecorder.IsRecording)
            {
                _wavRecorder.WriteSamples(samples[..read]);
            }

            return read;
        }
    }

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

        _wavRecorder.Dispose();
    }

    private void ApplyInputsUnsafe()
    {
        for (int i = 0; i < 2; i++)
        {
            int port = i + 1;
            _machine.Bus.SetJoystick(port, _remoteButtons[i] | _keyboardButtons[i] | _gamepadButtons[i]);
            _machine.Bus.SetFire2(port, _fire2Pressed[i]);
        }

        _machine.Bus.SetPauseOrStart(_pauseOrStartPressed);
    }
}
