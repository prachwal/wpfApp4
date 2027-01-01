using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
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
    byte[]? CartridgeImage,
    string? TapePath = null);

public sealed partial class CreatiVisionEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable, IMatrixKeyboard
{
    private const int SaveStateVersion = 1;
    private const int FrameRate = 60;

    private readonly ILocalizationService _localization;
    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly JoystickButtons[] _remoteButtons = new JoystickButtons[2];
    private readonly JoystickButtons[] _gamepadButtons = new JoystickButtons[2];

    private CreatiVisionMachine _machine;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private string? _tapePath;
    private long _frameVersion;
    private bool _disposed;
    private string _currentProfile = CreatiVisionMachine.ProfileCreatiVision;

    public CreatiVisionEmulatorSession(ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _localization = localization;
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
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }
    internal JoystickButtons GetJoystickButtons(int port) { lock (_sync) return port is 1 or 2 ? (_remoteButtons[port - 1] | _gamepadButtons[port - 1]) : JoystickButtons.None; }
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("bios", ["creativision/bios.rom"])];
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _currentProfile;
    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgeImage is not null; } }
    public string? CartridgePath { get { lock (_sync) return _cartridgePath; } }
    public string? TapePath { get { lock (_sync) return _tapePath; } }
    public string? TapeState { get { lock (_sync) return _machine.Bus.Tape is { } tape ? (tape.Playing ? "playing" : "stopped") : null; } }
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
                if (_cartridgePath is { } cartridge) media.Add(new("cartridge", cartridge, false));
                if (_tapePath is { } tape) media.Add(new("tape", tape, false));
                return media;
            }
        }
    }

    public bool SelectProfile(string profileId) => true;

    public void PowerCycle()
    {
        lock (_sync)
        {
            RecreateMachine();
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

    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            List<PcKey> keys = [];
            foreach (char character in text)
            {
                string name = character == ' ' ? "Space" : character is '\r' or '\n' ? "Enter" : character.ToString();
                if (!PcKeyParser.TryParse(name, out PcKey key) || !_machine.Bus.SetPcKey(key, PcKeyModifiers.None, true))
                {
                    _machine.Bus.ReleaseAllKeys();
                    return false;
                }
                _machine.Bus.SetPcKey(key, PcKeyModifiers.None, false);
                keys.Add(key);
            }
            foreach (PcKey key in keys)
            {
                _machine.Bus.SetPcKey(key, PcKeyModifiers.None, true);
                _machine.StepFrame();
                _machine.StepFrame();
                _machine.Bus.SetPcKey(key, PcKeyModifiers.None, false);
                _machine.StepFrame();
            }
            return true;
        }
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
            var state = new CreatiVisionSaveState(
                SaveStateVersion,
                TotalCycles,
                _machine.Capture(),
                _cartridgePath,
                _cartridgeImage,
                _tapePath);
            return JsonSerializer.SerializeToUtf8Bytes(state);
        }
    }

    public void LoadState(byte[] data)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            var state = JsonSerializer.Deserialize<CreatiVisionSaveState>(data);
            if (state is not null && state.Version == SaveStateVersion)
            {
                CreatiVisionMachine machine = CreateMachine(state.CartridgeImage);
                machine.Restore(state.Machine);
                if (state.TapePath is { } tape && machine.Bus.Tape is not null)
                    MediaLocks.Claim(this, "tape", tape, false);

                _cartridgePath = state.CartridgePath;
                _cartridgeImage = state.CartridgeImage;
                _tapePath = machine.Bus.Tape is null ? null : state.TapePath;
                _machine = machine;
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
                RecreateMachine();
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
            RecreateMachine();
            ApplyInputsUnsafe();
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
            if (!string.Equals(Path.GetExtension(fullPath), ".wav", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException("CreatiVision cassette images must be PCM WAV files.");

            var tape = new CreatiVisionTape(File.ReadAllBytes(fullPath));
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "tape", fullPath, false);
                _machine.Bus.Tape = tape;
                _tapePath = fullPath;
                LastError = null;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
        {
            LastError = ex is MediaInUseException ? MediaInUseException.Describe(MediaInUseException.MessageKey, path, _localization) : ex.Message;
            return false;
        }
    }

    public bool TapeControl(string action)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (action.Equals("record", StringComparison.OrdinalIgnoreCase))
            {
                if (_machine.Bus.Tape is { } playing) playing.Playing = false;
                _machine.Bus.TapeRecorder.Start();
                return true;
            }
            if (action.Equals("stop", StringComparison.OrdinalIgnoreCase) && _machine.Bus.TapeRecorder.IsRecording)
            {
                _machine.Bus.TapeRecorder.Stop();
                return true;
            }
            if (_machine.Bus.Tape is not { } tape) return false;

            switch (action.ToLowerInvariant())
            {
                case "play": tape.Playing = true; break;
                case "stop": tape.Playing = false; break;
                case "rewind": tape.Rewind(); break;
                case "eject":
                    _machine.Bus.Tape = null;
                    _tapePath = null;
                    break;
                default: return false;
            }
            LastError = null;
            return true;
        }
    }

    public bool SaveTape(string filePath)
    {
        lock (_sync)
        {
            var recorder = _machine.Bus.TapeRecorder;
            return recorder.HasSignal && !recorder.IsRecording && TapeWaveFile.Save(filePath, recorder.ToWave(CreatiVisionBus.ClockHz));
        }
    }

    private void RecreateMachine()
    {
        CreatiVisionTape? tape = _machine.Bus.Tape;
        var recording = _machine.Bus.TapeRecorder.Capture();
        bool ioAttached = _machine.Bus.IoCardAttached;
        byte ioInput = _machine.Bus.IoInput;
        _machine = CreateMachine(_cartridgeImage);
        _machine.Bus.SetIoCardAttached(ioAttached);
        _machine.Bus.IoInput = ioInput;
        _machine.Bus.Tape = tape;
        _machine.Bus.TapeRecorder.Restore(recording);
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

    public void SetKey(string keyName, bool pressed) { lock (_sync) _machine.Bus.SetKey(keyName, pressed); }
    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed)
    {
        lock (_sync) return _machine.Bus.SetPcKey(key, modifiers, pressed);
    }
    public void ReleaseAllKeys() { lock (_sync) _machine.Bus.ReleaseAllKeys(); }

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
