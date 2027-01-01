using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.BbcMicro;
using WpfApp4.Services;

namespace WpfApp4.Modules.BbcMicro.Services;

public sealed record BbcMicroSaveState(
    int Version,
    string ProfileId,
    long TotalCycles,
    BbcMicroSnapshot Machine,
    string? CartridgePath,
    byte[]? CartridgeImage,
    string? TapePath = null,
    byte[]? TapeImage = null,
    int TapePosition = 0,
    long TapeRemaining = 0,
    bool TapePlaying = false);

public sealed partial class BbcMicroEmulatorSession : IRasterMachineSession, IMachineDebugSession, IMediaHolder, IWavRecordingSession, IEmulatorProfileSelector, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int FrameRate = BbcMicroBus.FrameRate;

    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly JoystickButtons[] _remoteButtons = new JoystickButtons[2];
    private readonly JoystickButtons[] _gamepadButtons = new JoystickButtons[2];
    private readonly string?[] _diskPaths = new string?[2];
    private readonly IDiskImage?[] _disks = new IDiskImage?[2];

    private BbcMicroMachine _machine;
    private BbcUefTape? _tape;
    private byte[]? _tapeImage;
    private string? _tapePath;
    private readonly SerialSocket _serial = new();
    public SerialSocket SerialSocket => _serial;
    public string? TapePath { get { lock (_sync) return _tapePath; } }
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private long _frameVersion;
    private bool _disposed;
    private bool _jimAttached;
    private bool _econetAttached;
    private byte _econetId;
    private static readonly BbcEconetNetwork LocalEconet = new() { ClockEnabled = true };
    private string _currentProfile = BbcMicroMachine.ProfileBbcB;

    public BbcMicroEmulatorSession(ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _printerHost = new( WpfApp4.Emu.Devices.Printers.PrinterTransport.Centronics, (_, capture) => _printCapture = capture);
        Profiles =
        [
            new(BbcMicroMachine.ProfileBbcB, localization.GetString("BbcMicro_ProfileB")),
            new(BbcMicroMachine.ProfileBbcA, localization.GetString("BbcMicro_ProfileA")),
            new(BbcMicroMachine.ProfileBbcB8271, localization.GetString("BbcMicro_Profile8271")),
            new(BbcMicroMachine.ProfileBbcBTube, localization.GetString("BbcMicro_ProfileTube"))
        ];
        _machine = CreateMachine(_currentProfile, _cartridgeImage);
        MediaLocks.Register(this);
    }

    public int FrameWidth => BbcVideoUla.FrameWidth;
    public int FrameHeight => BbcVideoUla.FrameHeight;
    public int FramesPerSecond => FrameRate;
    public int ClockHz => BbcMicroBus.ClockHz;
    public string CpuArchitecture => "MOS 6502";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => Mos6502Monitor.Instance;
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }
    internal JoystickButtons GetJoystickButtons(int port) { lock (_sync) return port is 1 or 2 ? (_remoteButtons[port - 1] | _gamepadButtons[port - 1]) : JoystickButtons.None; }
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        profileId == BbcMicroMachine.ProfileBbcBTube
        ? [new("os", ["bbcmicro/os12.rom", "bbcmicro/os.rom"]), new("basic", ["bbcmicro/basic2.rom", "bbcmicro/basic.rom"]), new("tube", ["bbcmicro/tube6502.rom"])]
        : [new("os", ["bbcmicro/os12.rom", "bbcmicro/os.rom"]), new("basic", ["bbcmicro/basic2.rom", "bbcmicro/basic.rom"])];
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public IReadOnlyList<string> AvailableProfileIds { get; } = [BbcMicroMachine.ProfileBbcB, BbcMicroMachine.ProfileBbcA, BbcMicroMachine.ProfileBbcB8271, BbcMicroMachine.ProfileBbcBTube];
    public string SelectedProfileId { get { lock (_sync) return _currentProfile; } }
    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgeImage is not null; } }
    public string? CartridgePath { get { lock (_sync) return _cartridgePath; } }
    private string? CurrentDiskPath(int driveIndex) => _disks[driveIndex] is RawDiskImage image ? image.FilePath : _diskPaths[driveIndex];
    public string? DiskPath(int driveIndex) { lock (_sync) return driveIndex is >= 0 and < 2 ? CurrentDiskPath(driveIndex) : null; }
    public bool IsDiskWritable(int driveIndex) { lock (_sync) return driveIndex is >= 0 and < 2 && _disks[driveIndex]?.IsWritable == true; }
    public string? LastError { get; private set; }
    public bool JimAttached { get { lock (_sync) return _jimAttached; } }
    public bool EconetAttached { get { lock (_sync) return _econetAttached; } }

    public bool SetEconetAttached(bool attached)
    {
        lock (_sync)
        {
            if (_econetAttached == attached) return true;
            _machine.Bus.ConnectEconet(attached ? LocalEconet : null);
            _econetAttached = attached;
            _econetId = _machine.Bus.EconetStationId;
            return true;
        }
    }

    public bool SetJimAttached(bool attached)
    {
        lock (_sync)
        {
            _machine.Bus.SetJimAttached(attached);
            _jimAttached = attached;
        }
        return true;
    }
    public int AudioSampleRate { get { lock (_sync) return _machine.SampleRate; } }
    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> uses = [];
                if (_tapePath is not null) uses.Add(new("tape", _tapePath, false));
                if (_cartridgePath is not null)
                {
                    uses.Add(new("cartridge", _cartridgePath, false));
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
            _ when string.Equals(profileId, BbcMicroMachine.ProfileBbcB, StringComparison.OrdinalIgnoreCase) => BbcMicroMachine.ProfileBbcB,
            _ when string.Equals(profileId, BbcMicroMachine.ProfileBbcA, StringComparison.OrdinalIgnoreCase) => BbcMicroMachine.ProfileBbcA,
            _ when string.Equals(profileId, BbcMicroMachine.ProfileBbcB8271, StringComparison.OrdinalIgnoreCase) => BbcMicroMachine.ProfileBbcB8271,
            _ when string.Equals(profileId, BbcMicroMachine.ProfileBbcBTube, StringComparison.OrdinalIgnoreCase) => BbcMicroMachine.ProfileBbcBTube,
            _ => null
        };
        if (normalized is null)
        {
            return false;
        }

        lock (_sync)
        {
            if (normalized == BbcMicroMachine.ProfileBbcBTube && TryLoadLocalRom("tube6502.rom") is not { Length: 2048 })
            {
                LastError = "BbcMicro_TubeRomRequired";
                return false;
            }
            LastError = null;
            _currentProfile = normalized;
            _machine = CreateMachine(_currentProfile, _cartridgeImage);
            ReattachDisksUnsafe();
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
            ReattachDisksUnsafe();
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
            _machine.Bus.SetTape(_tape);
            _gamepadButtons[0] = pad1;
            _gamepadButtons[1] = pad2;
            ApplyInputsUnsafe();
            BreakpointHit = false;

            if (_breakpoints.Count == 0)
            {
                _ = _machine.Machine.Run(BbcMicroBus.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < BbcMicroBus.CyclesPerFrame)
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

    private void ServeSerialUnsafe()
    {
        BbcMicroBus bus = _machine.Bus;
        _serial.Serve(bus, received =>
        {
            bus.SerialTransmitted += received;
            return () => bus.SerialTransmitted -= received;
        }, bus.ReceiveSerial);
    }

    public bool LoadTape(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            byte[] image = File.ReadAllBytes(fullPath);
            BbcUefTape tape = BbcUefTape.Parse(image);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "tape", fullPath, false);
                _tapePath = fullPath;
                _tapeImage = image;
                _tape = tape;
                _machine.Bus.SetTape(tape);
                LastError = null;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public bool TapeControl(string action)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (string.Equals(action, "record", StringComparison.OrdinalIgnoreCase))
            {
                _machine.Bus.StartTapeRecording();
                return true;
            }
            if (string.Equals(action, "stop", StringComparison.OrdinalIgnoreCase) && _machine.Bus.TapeRecorder.IsRecording)
            {
                _machine.Bus.TapeRecorder.Stop();
                _machine.Bus.UefRecorder.Stop();
                return true;
            }
            if (_machine.Bus.TapeRecorder.IsRecording) return false;
            if (_tape is null) return false;
            switch (action.ToLowerInvariant())
            {
                case "play": _tape.Playing = true; break;
                case "stop": _tape.Playing = false; break;
                case "rewind": _tape.Rewind(); break;
                case "eject":
                    _tape = null;
                    _tapeImage = null;
                    _tapePath = null;
                    _machine.Bus.SetTape(null);
                    break;
                default: return false;
            }
            return true;
        }
    }

    public bool SaveTape(string filePath)
    {
        lock (_sync)
        {
            if (string.Equals(Path.GetExtension(filePath), ".uef", StringComparison.OrdinalIgnoreCase))
            {
                if (!_machine.Bus.UefRecorder.HasData) return false;
                try { File.WriteAllBytes(filePath, _machine.Bus.UefRecorder.ToUef()); return true; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { LastError = ex.Message; return false; }
            }
            if (!_machine.Bus.TapeRecorder.HasSignal) return false;
            return TapeWaveFile.Save(filePath, _machine.Bus.TapeRecorder.ToWave(ClockHz));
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
            BbcMicroSaveState state = new(
                SaveStateVersion,
                _currentProfile,
                TotalCycles,
                _machine.Capture(),
                _cartridgePath,
                _cartridgeImage is null ? null : (byte[])_cartridgeImage.Clone(),
                _tapePath, _tapeImage, _tape?.Position ?? 0, _tape?.Remaining ?? 0, _tape?.Playing ?? false);
            return JsonSerializer.SerializeToUtf8Bytes(state);
        }
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            BbcMicroSaveState? state = JsonSerializer.Deserialize<BbcMicroSaveState>(data);
            if (state is { Version: SaveStateVersion, Machine: not null })
            {
                string profile = string.Equals(state.ProfileId, BbcMicroMachine.ProfileBbcBTube, StringComparison.OrdinalIgnoreCase)
                    ? BbcMicroMachine.ProfileBbcBTube
                    : string.Equals(state.ProfileId, BbcMicroMachine.ProfileBbcB8271, StringComparison.OrdinalIgnoreCase)
                    ? BbcMicroMachine.ProfileBbcB8271
                    : string.Equals(state.ProfileId, BbcMicroMachine.ProfileBbcA, StringComparison.OrdinalIgnoreCase)
                    ? BbcMicroMachine.ProfileBbcA
                    : BbcMicroMachine.ProfileBbcB;

                lock (MediaLocks.Sync)
                lock (_sync)
                {
                    if (state.CartridgePath is not null)
                    {
                        MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
                    }
                    if (state.TapePath is not null) MediaLocks.Claim(this, "tape", state.TapePath, false);
                    BbcUefTape? tape = state.TapeImage is null ? null : BbcUefTape.Parse(state.TapeImage);
                    tape?.Restore(state.TapePosition, state.TapeRemaining, state.TapePlaying);
                    _tape = tape;
                    _tapePath = state.TapePath;
                    _tapeImage = state.TapeImage;

                    _currentProfile = profile;
                    _cartridgePath = state.CartridgePath;
                    _cartridgeImage = state.CartridgeImage;
                    _econetAttached = state.Machine.Bus.Econet is not null;
                    _econetId = state.Machine.Bus.Econet?.StationId ?? 0;
                    _machine = CreateMachine(_currentProfile, _cartridgeImage, state.Machine.Bus.Tube?.Rom);
                    _machine.Restore(state.Machine);
                    _jimAttached = _machine.Bus.Jim is not null;
                    _machine.Bus.SetTape(_tape);
                    ReattachDisksUnsafe();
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
                ReattachDisksUnsafe();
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
            ReattachDisksUnsafe();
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
        if (driveIndex is < 0 or > 1 || string.IsNullOrWhiteSpace(path))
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

            long length = new FileInfo(fullPath).Length;
            string ext = Path.GetExtension(fullPath);
            bool doubleSided = ext.Equals(".dsd", StringComparison.OrdinalIgnoreCase);
            DiskGeometry geometry = ResolveDiskGeometry(length, doubleSided);
            bool writable = !new FileInfo(fullPath).IsReadOnly;
            RawDiskImage image = RawDiskImage.Open(fullPath, geometry, writable);

            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, $"drive{driveIndex}", fullPath, writable);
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
        if (driveIndex is < 0 or > 1)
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

    private static DiskGeometry ResolveDiskGeometry(long fileLength, bool doubleSided)
    {
        int sides = doubleSided ? 2 : 1;
        int bytesPerTrack = sides * 10 * 256;
        int tracks = (int)(fileLength / bytesPerTrack);
        if (tracks is not (40 or 80) && fileLength % bytesPerTrack == 0 && tracks > 0)
        {
            return new DiskGeometry(tracks, sides, 10, 256, FirstSector: 0);
        }
        return new DiskGeometry(tracks == 40 ? 40 : 80, sides, 10, 256, FirstSector: 0);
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

    private void ReattachDisksUnsafe()
    {
        for (int i = 0; i < _disks.Length; i++)
        {
            if (_disks[i] is { } disk)
            {
                _machine.InsertDisk(i, disk);
            }
        }
    }

    private BbcMicroMachine CreateMachine(string profile, byte[]? sidewaysRom, byte[]? tubeRom = null)
    {
        _machine?.Bus.ConnectEconet(null);
        byte[]? osRom = TryLoadLocalRom("os12.rom") ?? TryLoadLocalRom("os.rom");
        byte[]? basicRom = TryLoadLocalRom("basic2.rom") ?? TryLoadLocalRom("basic.rom");
        if (profile == BbcMicroMachine.ProfileBbcB8271) sidewaysRom ??= TryLoadLocalRom("dfs8271.rom");
        if (profile == BbcMicroMachine.ProfileBbcBTube) tubeRom ??= TryLoadLocalRom("tube6502.rom");
        BbcMicroMachine machine = BbcMicroMachine.Create(osRom: osRom, basicRom: basicRom, sidewaysRom: sidewaysRom, profile: profile, tubeRom: tubeRom);
        machine.Bus.SetJimAttached(_jimAttached);
        if (_econetAttached)
        {
            machine.Bus.ConnectEconet(LocalEconet, _econetId == 0 ? null : _econetId);
            _econetId = machine.Bus.EconetStationId;
        }
        machine.Bus.PrinterByte += value => _printCapture?.Add(value);
        machine.Bus.PrinterReady = () => _printCapture is not null;
        return machine;
    }

    private static byte[]? TryLoadLocalRom(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", "bbcmicro", fileName);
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
            _machine.Bus.ConnectEconet(null);
            MediaLocks.Unregister(this);
            _disposed = true;
        }

        _wavRecorder.Dispose();
        _printerHost.Dispose();
    }
}
