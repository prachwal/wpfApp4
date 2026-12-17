using System.IO;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Machines.Atari800;
using WpfApp4.Emu.Machines.Atari800.Chips;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Atari800.Services;

/// <summary>
/// Thread-safe host wrapper around <see cref="Atari800Machine"/> managing lazy ROM discovery,
/// NTSC/PAL frame stepping across Atari 800XL &amp; Atari 800 profiles, double-buffered BGRA frame publishing,
/// POKEY 44.1 kHz audio streaming, SIO .atr disk drive D1:, cartridge slot (.rom/.car), and keyboard/joystick.
/// </summary>
public sealed partial class Atari800EmulatorSession : IMediaHolder, IDisposable, IWavRecordingSession, IMachineDebugSession
{
    public const int FrameWidth = AtariGtia.Width;
    public const int FrameHeight = AtariGtia.Height;

    public static IReadOnlyList<Atari800Profile> AvailableProfiles => Atari800Profile.All;

    private readonly Lock _sync = new();
    private readonly Lock _frameSwapLock = new();
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private BuiltMachine? _built;
    private volatile FujiNetSio? _fujiNet;
    private byte[]? _customOsRom;
    private byte[]? _customBasicRom;
    private uint[] _backBuffer = [];
    private uint[] _frontBuffer = [];
    private int _frontWidth;
    private int _frontHeight;
    private long _publishedFrameVersion;
    private bool _optionPressed;
    private bool _selectPressed;
    private bool _startPressed;
    private AtariVideoConnection _videoConnection = AtariVideoConnection.SVideo;

    public Atari800EmulatorSession()
    {
        MediaLocks.Register(this); // asked about media only, which is empty until one is inserted
        _printerHost = new PrinterHost(PrinterTransport.Sio, AttachPrinter, () => new AtasciiFilter());
        _printerHost.Changed += OnPrinterHostChanged;
        UpdateRomProbeStatus();
    }

    public Atari800Profile SelectedProfile { get; private set; } = AvailableProfiles[0];

    public bool HasValidRoms { get; private set; }

    public string RomSourceDescription { get; private set; } = "Missing ROMs";

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    public string? MountedDiskPath { get; private set; }

    public string? MountedTapePath { get; private set; }

    public string? MountedCartridgePath { get; private set; }

    public string? TapeState
    {
        get
        {
            lock (_sync)
            {
                if (_built is null
                    || !_built.Devices.TryGetValue("cassette", out IDevice? dev)
                    || dev is not AtariCasTapeDeck deck
                    || !deck.HasTape)
                {
                    return null;
                }

                return deck.IsPlaying ? "Playing" : "Stopped";
            }
        }
    }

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

                return 44_100;
            }
        }
    }

    // No session lock: the emulation thread keeps it while it waits for FujiNet, and the UI reads these every tick.
    public bool FujiNetAttached => _fujiNet is not null;
    public bool FujiNetConnected => _fujiNet?.Connected ?? false;
    public int? FujiNetPort => _fujiNet?.Port;
    public FujiNetStatus? FujiNetStatus =>
        _fujiNet is { } device ? new(device.Port, device.Connected, device.LastFrame, device.Timeouts) : null;

    /// <summary>Runs <paramref name="action"/> only if the session is free within 20 ms; for work the UI tick can skip.</summary>
    public bool TryWhileIdle(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!_sync.TryEnter(TimeSpan.FromMilliseconds(20))) return false;
        try { action(); return true; }
        finally { _sync.Exit(); }
    }

    public void SetFujiNet(bool attached, int port = 9997)
    {
        lock (_sync)
        {
            if (attached == (_fujiNet is not null)) return;
            if (attached)
            {
                _fujiNet = new FujiNetSio(port);
                if (_built?.Devices["d1"] is AtariSioDiskDrive drive) drive.FujiNet = _fujiNet;
            }
            else
            {
                if (_built?.Devices["d1"] is AtariSioDiskDrive drive) drive.FujiNet = null;
                _fujiNet!.Dispose();
                _fujiNet = null;
            }
        }
    }

    /// <summary>The video connection the picture is made for; it is kept across machine rebuilds.</summary>
    public AtariVideoConnection VideoConnection
    {
        get { lock (_sync) return _videoConnection; }
    }

    public void SetVideoConnection(AtariVideoConnection connection)
    {
        lock (_sync)
        {
            _videoConnection = connection;
            if (_built?.Devices["bus"] is Atari800Bus bus) bus.VideoConnection = connection;
        }
    }

    internal Atari800Bus BusForTests => (Atari800Bus)_built!.Devices["bus"];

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
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _built!.Machine.Reset();
            ApplyConsoleButtonsUnsafe();
            TotalCycles = 0;
            PublishFrameUnsafe();
        }
    }

    public void PressSystemReset()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out Atari800Bus? bus, out _))
            {
                return;
            }

            bus!.PressReset();
            ApplyConsoleButtonsUnsafe();
        }
    }

    public void SetConsoleButtons(bool optionPressed, bool selectPressed, bool startPressed)
    {
        lock (_sync)
        {
            _optionPressed = optionPressed;
            _selectPressed = selectPressed;
            _startPressed = startPressed;
            ApplyConsoleButtonsUnsafe();
        }
    }

    public void Reconfigure(Atari800Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        lock (_sync)
        {
            _customOsRom = null;
            _customBasicRom = null;
            ReconfigureCoreUnsafe(profile);
        }
    }

    public void ReconfigureWithRoms(Atari800Profile profile, byte[] osRom, byte[]? basicRom = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(osRom);

        lock (_sync)
        {
            _customOsRom = (byte[])osRom.Clone();
            _customBasicRom = basicRom is null ? null : (byte[])basicRom.Clone();
            ReconfigureCoreUnsafe(profile);
        }
    }

    public bool StepAndPublishFrame(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            var drive = (AtariSioDiskDrive)_built!.Devices["d1"];
            drive.SioCancellationToken = cancellationToken;
            try
            {
            if (_breakpoints.Count == 0)
            {
                RunResult result = _built!.Machine.Run(SelectedProfile.CyclesPerFrame, cancellationToken);
                TotalCycles = _built.Machine.TotalCpuCycles;
                PublishFrameUnsafe();
                return result.Reason == StopReason.BreakpointHit;
            }

            if (!TryGetBusAndCpuUnsafe(out _, out IDebuggableCpu? cpu))
            {
                return false;
            }

            ICpuInstructionSlice? slice = cpu as ICpuInstructionSlice;
            long frameCycles = 0;
            long frameBudget = SelectedProfile.CyclesPerFrame;
            while (frameCycles < frameBudget)
            {
                RunResult stepResult = _built!.Machine.Run(1, cancellationToken);
                if (stepResult.CyclesExecuted <= 0)
                {
                    break;
                }

                frameCycles += stepResult.CyclesExecuted;
                bool atBoundary = slice is null || !slice.IsInstructionSliceContinuation;
                if (atBoundary && _breakpoints.Contains((ushort)cpu!.ProgramCounter))
                {
                    BreakpointHit = true;
                    break;
                }
            }

            TotalCycles = _built!.Machine.TotalCpuCycles;
            PublishFrameUnsafe();
            return BreakpointHit;
            }
            finally { drive.SioCancellationToken = default; }
        }
    }

    public CpuMonitorDefinition? MonitorDefinition => Mos6502Monitor.Instance;

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            if (!TryGetBusAndCpuUnsafe(out _, out IDebuggableCpu? cpu))
            {
                return [];
            }

            return
            [
                new("PC", unchecked((uint)cpu!.GetRegister("PC")), 16),
                new("A", unchecked((uint)cpu.GetRegister("A")), 8),
                new("X", unchecked((uint)cpu.GetRegister("X")), 8),
                new("Y", unchecked((uint)cpu.GetRegister("Y")), 8),
                new("SP", unchecked((uint)cpu.GetRegister("SP")), 8),
                new("P", unchecked((uint)cpu.GetRegister("P")), 8)
            ];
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
            if (!TryGetBusAndCpuUnsafe(out Atari800Bus? bus, out _))
            {
                return [];
            }

            byte[] buffer = new byte[length];
            for (int i = 0; i < length; i++)
            {
                buffer[i] = bus!.Peek(unchecked((ushort)(address + i)));
            }

            return buffer;
        }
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
            if (!TryGetBusAndCpuUnsafe(out Atari800Bus? bus, out IDebuggableCpu? cpu))
            {
                return string.Empty;
            }

            return Disassembler6502.Disassemble(
                (ushort)address,
                instructionCount,
                addr => bus!.Peek(addr),
                (ushort)cpu!.ProgramCounter,
                _breakpoints);
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out _, out IDebuggableCpu? cpu))
            {
                return;
            }

            ICpuInstructionSlice? slice = cpu as ICpuInstructionSlice;
            const int maxCyclesPerInstructionStep = 128;
            for (int i = 0; i < maxCyclesPerInstructionStep; i++)
            {
                _ = _built!.Machine.Run(1, CancellationToken.None);
                if (cpu!.Halted || slice is null || !slice.IsInstructionSliceContinuation)
                {
                    break;
                }
            }

            TotalCycles = _built!.Machine.TotalCpuCycles;
            PublishFrameUnsafe();
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            if (_breakpoints.Add((ushort)address))
            {
                return true;
            }

            _ = _breakpoints.Remove((ushort)address);
            return false;
        }
    }

    public void ClearBreakpoints()
    {
        lock (_sync)
        {
            _breakpoints.Clear();
            BreakpointHit = false;
        }
    }

    public IReadOnlyList<uint> GetBreakpoints()
    {
        lock (_sync)
        {
            if (_breakpoints.Count == 0)
            {
                return [];
            }

            uint[] sorted = [.. _breakpoints];
            Array.Sort(sorted);
            return sorted;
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
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is Atari800Bus bus)
            {
                if (port >= 1 && port <= bus.JoystickPorts)
                {
                    bus.SetJoystick(port, buttons);
                }
            }
        }
    }

    public JoystickButtons GetJoystick(int port)
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is Atari800Bus bus)
            {
                if (port >= 1 && port <= bus.JoystickPorts)
                {
                    return bus.GetJoystick(port);
                }
            }

            return JoystickButtons.None;
        }
    }

    public bool InsertDisk(string filePath, int driveIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(filePath) || driveIndex != 0)
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("d1", out IDevice? dev) || dev is not AtariSioDiskDrive drive)
            {
                return false;
            }

            try
            {
                MediaLocks.Claim(this, $"disk-{driveIndex}", filePath, writable: false);
                drive.Insert(filePath, writable: false);
                MountedDiskPath = filePath;
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        if (driveIndex != 0)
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

            if (!_built!.Devices.TryGetValue("d1", out IDevice? dev) || dev is not AtariSioDiskDrive drive)
            {
                return false;
            }

            drive.Eject();
            MountedDiskPath = null;
            return true;
        }
    }

    public bool LoadTape(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("cassette", out IDevice? dev) || dev is not AtariCasTapeDeck deck)
            {
                return false;
            }

            try
            {
                MediaLocks.Claim(this, "tape", filePath, writable: false);
                byte[] data = File.ReadAllBytes(filePath);
                deck.Load(Path.GetFileName(filePath), data);
                MountedTapePath = filePath;
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool TapeControl(string action)
    {
        if (string.IsNullOrWhiteSpace(action))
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

            if (!_built!.Devices.TryGetValue("cassette", out IDevice? dev) || dev is not AtariCasTapeDeck deck)
            {
                return false;
            }

            switch (action.Trim().ToUpperInvariant())
            {
                case "PLAY":
                    return deck.Play();
                case "STOP":
                    return deck.Stop();
                case "REWIND":
                    return deck.Rewind();
                case "EJECT":
                    bool ejected = deck.Eject();
                    if (ejected)
                    {
                        MountedTapePath = null;
                    }

                    return ejected;
                default:
                    return false;
            }
        }
    }

    public bool InsertCartridge(string filePath, AtariCartridgeSlot slot = AtariCartridgeSlot.Left)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out Atari800Bus? bus, out _))
            {
                return false;
            }

            try
            {
                IAtariCartridge cart = AtariCartridgeImage.Load(filePath, slot);
                bus!.InsertCartridge(cart);
                MountedCartridgePath = filePath;
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool EjectCartridge(AtariCartridgeSlot slot = AtariCartridgeSlot.Left)
    {
        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out Atari800Bus? bus, out _))
            {
                return false;
            }

            bus!.EjectCartridge(slot);
            if (slot == AtariCartridgeSlot.Left)
            {
                MountedCartridgePath = null;
            }

            return true;
        }
    }

    public Atari800SaveState CaptureSaveState()
    {
        lock (_sync)
        {
            if (_fujiNet is not null) throw new InvalidOperationException("Nie można zapisać ani wczytać stanu przy podłączonym FujiNet.");
            if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out Atari800Bus? bus, out IDebuggableCpu? cpu))
            {
                throw new InvalidOperationException("Atari 800 machine is not initialized.");
            }

            return Atari800SaveState.Capture(bus!, cpu!, SelectedProfile.Id, TotalCycles);
        }
    }

    public void RestoreSaveState(Atari800SaveState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (_sync)
        {
            if (_fujiNet is not null) throw new InvalidOperationException("Nie można zapisać ani wczytać stanu przy podłączonym FujiNet.");
            LastError = null;
            Atari800Profile targetProfile = Atari800Profile.FindById(state.ProfileId)
                ?? throw new InvalidDataException($"Unknown Atari 800 profile '{state.ProfileId}'.");
            Atari800Profile previousProfile = SelectedProfile;
            BuiltMachine? previousBuilt = _built;
            string? previousDisk = MountedDiskPath;
            string? previousCartridge = MountedCartridgePath;
            long previousCycles = TotalCycles;
            try
            {
                SwitchProfileIfNeededUnsafe(targetProfile);

                if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out Atari800Bus? bus, out IDebuggableCpu? cpu))
                {
                    throw new InvalidOperationException("Atari 800 ROMs are not available for the snapshot profile.");
                }

                // Nowo zbudowana 800 ma domyślnie BASIC w slocie; stan zapisany bez kartridża go nie oczekuje.
                if (!ReferenceEquals(_built, previousBuilt) && state.LeftCartridge is null && bus!.LeftCartridge is not null)
                {
                    bus.EjectCartridge(AtariCartridgeSlot.Left);
                    MountedCartridgePath = null;
                }

                state.Restore(bus!, cpu!);
                TotalCycles = state.TotalCycles;
                BreakpointHit = false;
                PublishFrameUnsafe();
            }
            catch
            {
                // A rejected snapshot must leave the running machine and its media untouched.
                SelectedProfile = previousProfile;
                _built = previousBuilt;
                MountedDiskPath = previousDisk;
                MountedCartridgePath = previousCartridge;
                TotalCycles = previousCycles;
                UpdateRomProbeStatus();
                throw;
            }
        }
    }

    public byte[] SaveStateToBytes()
    {
        lock (_sync)
        {
            if (_fujiNet is not null) throw new InvalidOperationException("Nie można zapisać ani wczytać stanu przy podłączonym FujiNet.");
            if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out Atari800Bus? bus, out IDebuggableCpu? cpu))
            {
                throw new InvalidOperationException("Atari 800 machine is not initialized.");
            }

            return Atari800SaveState.Capture(bus!, cpu!, SelectedProfile.Id, TotalCycles).Serialize();
        }
    }

    public void LoadStateFromBytes(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Atari800SaveState state = Atari800SaveState.Deserialize(data);
        RestoreSaveState(state);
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

            if (_built!.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is Atari800Keyboard keyboard)
            {
                keyboard.TypeAscii(text);
            }
        }
    }

    public void SetKeyCode(byte? keyCode, bool shift = false, bool control = false)
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            if (_built!.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is Atari800Keyboard keyboard)
            {
                keyboard.SetKeyCode(keyCode, shift, control);
            }
        }
    }

    public void SetBreak(bool pressed)
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            if (_built!.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is Atari800Keyboard keyboard)
            {
                keyboard.SetBreak(pressed);
            }
        }
    }

    public static string ReadScreenText() => string.Empty;

    private void ReconfigureCoreUnsafe(Atari800Profile profile)
    {
        SelectedProfile = profile;
        LastError = null;
        _built = null;
        MountedDiskPath = null;
        MountedTapePath = null;
        MountedCartridgePath = null;
        TotalCycles = 0;
        BreakpointHit = false;

        if (!EnsureInitializedUnsafe())
        {
            UpdateRomProbeStatus();
            return;
        }

        _built!.Machine.Reset();
        ApplyConsoleButtonsUnsafe();
        TotalCycles = 0;
        PublishFrameUnsafe();
    }

    private void ApplyConsoleButtonsUnsafe()
    {
        if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is Atari800Bus bus)
        {
            bus.SetConsoleButtons(_optionPressed, _selectPressed, _startPressed);
        }
    }

    private bool TryGetBusAndCpuUnsafe(out Atari800Bus? bus, out IDebuggableCpu? cpu)
    {
        if (_built is not null
            && _built.Devices.TryGetValue("bus", out IDevice? dev)
            && dev is Atari800Bus atariBus
            && _built.Machine.Cpu is IDebuggableCpu debugCpu)
        {
            bus = atariBus;
            cpu = debugCpu;
            return true;
        }

        bus = null;
        cpu = null;
        return false;
    }

    private void SwitchProfileIfNeededUnsafe(Atari800Profile targetProfile)
    {
        if (Equals(SelectedProfile, targetProfile))
        {
            return;
        }

        SelectedProfile = targetProfile;
        _built = null;
        MountedDiskPath = null;
        MountedTapePath = null;
        MountedCartridgePath = null;
        TotalCycles = 0;
        UpdateRomProbeStatus();
    }

    private bool EnsureInitializedUnsafe()
    {
        if (_built is not null)
        {
            return true;
        }

        byte[]? osRom = _customOsRom;
        byte[]? basicRom = _customBasicRom;
        string? osFileName = null;
        osRom ??= TryReadRom(SelectedProfile.OsRomFileNames, SelectedProfile.OsRomSizeBytes, out osFileName);
        if (SelectedProfile.IsXl)
        {
            basicRom ??= TryReadRom(SelectedProfile.BasicRomFileNames, Atari800Profile.BasicRomSizeBytes, out _);
        }

        if (osRom?.Length != SelectedProfile.OsRomSizeBytes
            || (SelectedProfile.IsXl && basicRom?.Length != Atari800Profile.BasicRomSizeBytes))
        {
            HasValidRoms = false;
            RomSourceDescription = "Missing ROMs";
            return false;
        }

        _built = Atari800Machine.Create(SelectedProfile, osRom, basicRom);
        ((Atari800Bus)_built.Devices["bus"]).VideoConnection = _videoConnection;
        ((AtariSioDiskDrive)_built.Devices["d1"]).FujiNet = _fujiNet;
        AttachPrinter(_printerHost.Profile, _printerHost.Capture);
        HasValidRoms = true;
        RomSourceDescription = osFileName ?? $"{SelectedProfile.Id} (custom)";
        TotalCycles = 0;
        if (!SelectedProfile.IsXl && _customOsRom is null)
        {
            InsertBasicCartridgeUnsafe();
        }

        ApplyConsoleButtonsUnsafe();
        return true;
    }

    // Atari 800 nie ma BASIC na płycie: był na kartridżu w lewym slocie. Bez pliku ROM startuje Memo Pad.
    private void InsertBasicCartridgeUnsafe()
    {
        byte[]? basic = TryReadRom(SelectedProfile.BasicRomFileNames, Atari800Profile.BasicRomSizeBytes, out string? fileName);
        if (basic is null || !TryGetBusAndCpuUnsafe(out Atari800Bus? bus, out _))
        {
            return;
        }

        bus!.InsertCartridge(AtariCartridgeImage.Create(basic, Path.GetFileNameWithoutExtension(fileName!)));
        MountedCartridgePath = FindRomFile("atari800", fileName!);
    }

    private void UpdateRomProbeStatus()
    {
        _ = TryReadRom(SelectedProfile.OsRomFileNames, SelectedProfile.OsRomSizeBytes, out string? osFileName);
        bool basicOk = !SelectedProfile.IsXl
            || TryReadRom(SelectedProfile.BasicRomFileNames, Atari800Profile.BasicRomSizeBytes, out _) is not null;

        HasValidRoms = osFileName is not null && basicOk;
        RomSourceDescription = HasValidRoms ? osFileName! : "Missing ROMs";
    }

    /// <summary>Returns the first candidate that exists with the expected size.</summary>
    private static byte[]? TryReadRom(IReadOnlyList<string> fileNames, int expectedSize, out string? usedFileName)
    {
        foreach (string fileName in fileNames)
        {
            string? path = FindRomFile("atari800", fileName);
            if (path is null || new FileInfo(path).Length != expectedSize)
            {
                continue;
            }

            try
            {
                byte[] data = File.ReadAllBytes(path);
                usedFileName = fileName;
                return data;
            }
            catch (IOException)
            {
            }
        }

        usedFileName = null;
        return null;
    }

    private void PublishFrameUnsafe()
    {
        if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not Atari800Bus bus)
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

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> media = [];
                if (_built is not null && _built.Devices.TryGetValue("d1", out IDevice? d1)
                    && d1 is AtariSioDiskDrive { ImagePath: { } disk } drive)
                {
                    media.Add(new MediaUse("disk-0", disk, drive.IsWritable));
                }

                if (MountedTapePath is { } tape)
                {
                    media.Add(new MediaUse("tape", tape, Writable: false));
                }

                return media;
            }
        }
    }

    public void Dispose()
    {
        SetFujiNet(false);
        _printerHost.Changed -= OnPrinterHostChanged;
        _printerHost.Dispose();
        MediaLocks.Unregister(this);
        _wavRecorder.Dispose();
    }
}
