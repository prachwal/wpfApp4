using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.SinclairQl;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Services;

namespace WpfApp4.Modules.SinclairQl.Services;

public sealed record SinclairQlSaveState(int Version, string ProfileId, long TotalCycles, SinclairQlMachineSnapshot Machine, string?[] MediaPaths);

/// <summary>Scoped QL host session. Local ROMs are read from roms/sinclairql; absent firmware leaves a blank ROM for hardware tests.</summary>
public sealed class SinclairQlEmulatorSession : IRasterMachineSession, IEmulatorMicrodriveController, IEmulatorJoystickController, IMediaHolder, IWavRecordingSession, IStereoAudioStreamSource, IDisposable
{
    private static readonly int[] SupportedJoystickPorts = [1, 2];
    public IReadOnlyList<int> JoystickPorts => SupportedJoystickPorts;
    public const int FramesPerSecond = 50;
    private const int SaveStateVersion = 1;
    private const long MaxStateFileBytes = 4 * 1024 * 1024;
    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly JoystickButtons[] _remoteButtons = new JoystickButtons[2];
    private readonly JoystickButtons[] _gamepadButtons = new JoystickButtons[2];
    private readonly QlMicrodriveImage?[] _driveImages = new QlMicrodriveImage?[2];
    private readonly string?[] _drivePaths = new string?[2];
    private readonly MediaFileVersion?[] _driveVersions = new MediaFileVersion?[2];
    private readonly bool[] _driveWritable = new bool[2];
    private readonly bool[] _driveChanged = new bool[2];
    private SinclairQlMachine _machine;
    private readonly WavStreamRecorder _wavRecorder = new();
    private bool _hasRom;
    private long _frameVersion;

    public SinclairQlEmulatorSession() : this(FindLocalRom) { }

    internal SinclairQlEmulatorSession(Func<string, string?> findRom)
    {
        ArgumentNullException.ThrowIfNull(findRom);
        _findRom = findRom;
        SelectedProfile = SinclairQlProfile.All[0];
        _machine = CreateMachine(SelectedProfile, out _hasRom);
        MediaLocks.Register(this);
    }

    private readonly Func<string, string?> _findRom;
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }
    internal JoystickButtons GetJoystickButtons(int port) { lock (_sync) return port is 1 or 2 ? (_remoteButtons[port - 1] | _gamepadButtons[port - 1]) : JoystickButtons.None; }
    public SinclairQlProfile SelectedProfile { get; private set; }
    public bool HasRom { get { lock (_sync) return _hasRom; } }
    internal string? LastMediaErrorPath { get; private set; }
    public int FrameWidth => Zx8301Video.Width;
    public int FrameHeight => Zx8301Video.Height;
    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;
    public int ClockHz => SinclairQlProfile.CpuClockHz;
    public int SampleRate => _machine.Peripheral.Sound.SampleRate;
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public int ReadStereoSamples(Span<short> interleaved)
    {
        lock (_sync)
        {
            int frames = _machine.Peripheral.Sound.ReadStereoSamples(interleaved);
            if (frames > 0 && _wavRecorder.IsRecording) _wavRecorder.WriteSamples(interleaved[..(frames * 2)]);
            return frames;
        }
    }
    public int ReadSamples(Span<short> destination)
    {
        lock (_sync) return _machine.Peripheral.Sound.ReadSamples(destination);
    }
    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, SampleRate, 2);
    public string? StopWavRecording() => _wavRecorder.Stop();
    public string CpuArchitecture => "Motorola 68008-compatible (68000 core)";
    public uint MaximumDebugAddress => SinclairQlBus.AddressMask;
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public string SelectedProfileId => SelectedProfile.Id;
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("system", [$"sinclairql/{SinclairQlProfile.All.First(p => p.Id == profileId).RomFileName}"])];
    public bool SystemRomExists(string path) => LocalRomFiles.ExistsInParents(path);
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } = [.. SinclairQlProfile.All.Select(p => new EmulatorProfileInfo(p.Id, p.DisplayName))];
    public IReadOnlyList<EmulatorMicrodrive> Microdrives
    {
        get { lock (_sync) { PollDriveDirty(); return [.. Enumerable.Range(0, 2).Select(i => new EmulatorMicrodrive(i, _drivePaths[i] is null ? null : Path.GetFileName(_drivePaths[i]), 0, _machine.Peripheral.IsMicrodriveMotorOn, _machine.Peripheral.IsMicrodriveWriteProtected(i), _driveChanged[i]))]; } }
    }
    public string? MicrodriveError { get; private set; }
    public SerialSocket SerialSocket { get; } = new();
    public IReadOnlyList<MediaUse> MediaInUse
    {
        get { lock (_sync) return [.. Enumerable.Range(0, 2).Where(i => _drivePaths[i] is not null).Select(i => new MediaUse($"mdv{i + 1}", _drivePaths[i]!, _driveWritable[i]))]; }
    }

    public bool SelectProfile(string profileId)
    {
        if (SinclairQlProfile.FindById(profileId) is not { } profile) return false;
        lock (_sync) { ReplaceMachine(profile); return true; }
    }
    public void PowerCycle() { lock (_sync) ReplaceMachine(SelectedProfile); }
    public void Reset() { lock (_sync) { _machine.Reset(); ApplyJoysticksUnsafe(); TotalCycles = 0; _frameVersion++; } }
    public bool StepFrame()
    {
        Func<int, JoystickButtons>? perPort = HostGamepadForPort;
        JoystickButtons pad1 = perPort is not null ? perPort(1) : JoystickButtons.None;
        JoystickButtons pad2 = perPort is not null ? perPort(2) : JoystickButtons.None;
        lock (_sync)
        {
            ServeSerialUnsafe();
            _gamepadButtons[0] = pad1;
            _gamepadButtons[1] = pad2;
            ApplyJoysticksUnsafe();
            BreakpointHit = false;
            long budget = ClockHz / FramesPerSecond;
            long executed = 0;
            while (executed < budget && !BreakpointHit)
            {
                long cycles = _breakpoints.Count == 0
                    ? _machine.Machine.Run(budget - executed, CancellationToken.None).CyclesExecuted
                    : _machine.Machine.RunInstruction();
                if (cycles <= 0) break;
                executed += cycles;
                BreakpointHit = _breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter & MaximumDebugAddress);
            }
            TotalCycles += executed;
            PollDriveDirty();
            _frameVersion++;
            return BreakpointHit;
        }
    }
    public void StepInstruction() { lock (_sync) { ServeSerialUnsafe(); TotalCycles += _machine.Machine.RunInstruction(); PollDriveDirty(); _frameVersion++; } }
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0) return false;
        ushort[] keys = new ushort[text.Length];
        int count = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n' && i != 0 && text[i - 1] == '\r') continue;
            if (!QlKeyboardMap.TryMapText(text[i], out keys[count])) return false;
            count++;
        }
        lock (_sync) _machine.Ipc.QueueTextKeys(keys.AsSpan(0, count));
        return true;
    }
    internal void SetHostMatrixRows(ReadOnlySpan<byte> rows) { lock (_sync) _machine.Ipc.SetHostMatrixRows(rows); }
    internal byte GetMatrixRow(int row) { lock (_sync) return _machine.Ipc.ReadMatrixRow(row); }
    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is < 1 or > 2) return false;
        JoystickButtons buttons = (up ? JoystickButtons.Up : 0)
            | (down ? JoystickButtons.Down : 0)
            | (left ? JoystickButtons.Left : 0)
            | (right ? JoystickButtons.Right : 0)
            | (fire ? JoystickButtons.Fire : 0);
        lock (_sync)
        {
            _remoteButtons[port - 1] = buttons;
            ApplyJoysticksUnsafe();
        }
        return true;
    }

    private void ApplyJoysticksUnsafe()
    {
        for (int i = 0; i < 2; i++)
        {
            JoystickButtons combined = _remoteButtons[i] | _gamepadButtons[i];
            _machine.Ipc.SetJoystick(
                i,
                (combined & JoystickButtons.Up) != 0,
                (combined & JoystickButtons.Down) != 0,
                (combined & JoystickButtons.Left) != 0,
                (combined & JoystickButtons.Right) != 0,
                (combined & JoystickButtons.Fire) != 0);
        }
    }
    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("Frame must be 512x256.", nameof(bgra));
        lock (_sync)
        {
            if (lastVersion == _frameVersion) return false;
            lastVersion = _frameVersion;
            _machine.CopyFrameTo(bgra);
            return true;
        }
    }
    public byte[] SaveState()
    {
        lock (_sync) return JsonSerializer.SerializeToUtf8Bytes(new SinclairQlSaveState(SaveStateVersion, SelectedProfile.Id, TotalCycles, _machine.Capture(), (string?[])_drivePaths.Clone()));
    }
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateFileBytes) throw new InvalidDataException("QL state file is too large.");
        SinclairQlSaveState? state = JsonSerializer.Deserialize<SinclairQlSaveState>(data);
        if (state is not { Version: SaveStateVersion, Machine: not null, MediaPaths.Length: 2 } || SinclairQlProfile.FindById(state.ProfileId) is not { } profile || state.TotalCycles < 0)
            throw new InvalidDataException("Not a Sinclair QL save state.");
        if (state.Machine.Peripheral.DriveStreams.Length != 2) throw new InvalidDataException("Invalid QL Microdrive state.");
        lock (_sync)
        {
            for (int i = 0; i < 2; i++)
            {
                if (!string.Equals(state.MediaPaths[i], _drivePaths[i], StringComparison.OrdinalIgnoreCase)
                    || (state.MediaPaths[i] is null) != (state.Machine.Peripheral.DriveStreams[i] is null))
                    throw new InvalidDataException("Insert the same Microdrive cartridges before loading this state.");
            }
        }
        SinclairQlMachine machine = CreateMachine(profile, out bool hasRom);
        machine.Restore(state.Machine);
        lock (_sync)
        {
            _machine = machine; SelectedProfile = profile; _hasRom = hasRom; TotalCycles = state.TotalCycles; BreakpointHit = false;
            for (int i = 0; i < 2; i++)
            {
                _driveImages[i] = machine.Peripheral.GetMicrodriveImage(i);
                _driveWritable[i] = _driveImages[i] is not null && !machine.Peripheral.IsMicrodriveWriteProtected(i);
                _driveChanged[i] = _driveImages[i] is not null;
            }
            _frameVersion++;
        }
    }
    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            List<CpuRegisterSnapshot> values = [new("PC", (uint)cpu.GetRegister("PC"), 24)];
            for (int i = 0; i < 8; i++) { values.Add(new($"D{i}", (uint)cpu.GetRegister($"D{i}"), 32)); values.Add(new($"A{i}", (uint)cpu.GetRegister($"A{i}"), 32)); }
            values.Add(new("SR", (uint)cpu.GetRegister("SR"), 16)); return values;
        }
    }
    public byte[] ReadMemory(uint address, int length) { ArgumentOutOfRangeException.ThrowIfNegative(length); lock (_sync) { byte[] result = new byte[length]; for (int i = 0; i < length; i++) result[i] = _machine.Bus.Read(address + (uint)i); return result; } }
    public string DisassembleAt(uint address, int instructionCount) { lock (_sync) return Disassembler68000.Disassemble(address, instructionCount, _machine.Bus.Read, _machine.Machine.Cpu.ProgramCounter, _breakpoints, MaximumDebugAddress); }
    public bool ToggleBreakpoint(uint address) { lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }
    public bool InsertMicrodriveCartridge(int index, string filePath)
    {
        if (index is < 0 or > 1 || !File.Exists(filePath) || !string.Equals(Path.GetExtension(filePath), ".mdv", StringComparison.OrdinalIgnoreCase))
        {
            LastMediaErrorPath = null;
            return FailMedia("Invalid .mdv file or drive index.");
        }
        try
        {
            bool writable = !new FileInfo(filePath).IsReadOnly;
            MediaFileVersion version = MediaFileVersion.Of(filePath);
            byte[] data = File.ReadAllBytes(filePath); QlMicrodriveImage image = QlMicrodriveImage.Parse(data);
            lock (MediaLocks.Sync) lock (_sync)
            {
                MediaLocks.Claim(this, $"mdv{index + 1}", filePath, writable);
                _machine.Peripheral.EjectMicrodrive(index);
                _machine.Peripheral.InsertMicrodrive(index, image, writable);
                _driveImages[index] = image; _drivePaths[index] = Path.GetFullPath(filePath); _driveVersions[index] = version; _driveWritable[index] = writable; _driveChanged[index] = false;
            }
            LastMediaErrorPath = null; MicrodriveError = null; return true;
        }
        catch (MediaInUseException)
        {
            LastMediaErrorPath = filePath;
            return FailMedia(MediaInUseException.MessageKey);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            LastMediaErrorPath = null;
            return FailMedia(ex.Message);
        }
    }
    public bool EjectMicrodriveCartridge(int index)
    {
        if (index is < 0 or > 1) { LastMediaErrorPath = null; return FailMedia("Invalid Microdrive index."); }
        bool needsSave;
        lock (_sync) { PollDriveDirty(); needsSave = _driveChanged[index]; }
        if (needsSave && !SaveMicrodriveCartridge(index)) return false;
        lock (MediaLocks.Sync) lock (_sync)
        {
            _machine.Peripheral.EjectMicrodrive(index);
            _driveImages[index] = null; _drivePaths[index] = null; _driveVersions[index] = null; _driveWritable[index] = false; _driveChanged[index] = false;
        }
        LastMediaErrorPath = null; MicrodriveError = null;
        return true;
    }
    public bool CreateMicrodriveCartridge(int index, string filePath)
    {
        if (index is < 0 or > 1 || File.Exists(filePath)) { LastMediaErrorPath = null; return FailMedia("Cannot create Microdrive image."); }
        try { using (FileStream stream = new(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(new byte[QlMicrodriveImage.StreamLength]); return InsertMicrodriveCartridge(index, filePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LastMediaErrorPath = null; return FailMedia(ex.Message); }
    }
    public bool SaveMicrodriveCartridge(int index)
    {
        if (index is < 0 or > 1 || _drivePaths[index] is not { } path || _driveVersions[index] is not { } version) { LastMediaErrorPath = null; return FailMedia("No Microdrive image to save."); }
        try
        {
            lock (_sync)
            {
                PollDriveDirty();
                byte[] bytes = _machine.Peripheral.GetMicrodriveImage(index)?.CopyStream() ?? _driveImages[index]!.CopyStream();
                string destination = version.PathToWrite(path); string temp = destination + ".tmp";
                File.WriteAllBytes(temp, bytes); File.Move(temp, destination, true); version.Wrote(path, destination);
                _drivePaths[index] = destination; _driveChanged[index] = false;
            }
            LastMediaErrorPath = null; MicrodriveError = null; return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LastMediaErrorPath = null; return FailMedia(ex.Message); }
    }
    public bool SetMicrodriveWriteProtection(int index, bool writeProtected)
    {
        if (index is < 0 or > 1) return false;
        lock (MediaLocks.Sync) lock (_sync)
        {
            if (_driveImages[index] is null) return false;
            if (!writeProtected && _drivePaths[index] is { } path)
            {
                if (File.Exists(path) && new FileInfo(path).IsReadOnly)
                {
                    LastMediaErrorPath = null;
                    return FailMedia("Microdrive image file is read-only.");
                }
                try { MediaLocks.Claim(this, $"mdv{index + 1}", path, true); }
                catch (MediaInUseException)
                {
                    LastMediaErrorPath = path;
                    return FailMedia(MediaInUseException.MessageKey);
                }
            }
            _driveWritable[index] = !writeProtected;
            _machine.Peripheral.SetMicrodriveWritable(index, !writeProtected);
            LastMediaErrorPath = null;
            MicrodriveError = null;
        }
        return true;
    }
    public void Dispose()
    {
        SerialSocket.Serve((ISerialMachinePort?)null);
        MediaLocks.Unregister(this);
    }

    private void ServeSerialUnsafe() => SerialSocket.Serve((ISerialMachinePort)_machine.Peripheral);

    private void PollDriveDirty()
    {
        for (int i = 0; i < 2; i++)
        {
            if (_machine.Peripheral.ConsumeDriveDirty(i)) _driveChanged[i] = true;
        }
    }
    private bool FailMedia(string error) { MicrodriveError = error; return false; }
    private void ReplaceMachine(SinclairQlProfile profile)
    {
        _machine = CreateMachine(profile, out _hasRom);
        for (int i = 0; i < 2; i++) if (_driveImages[i] is { } image) _machine.Peripheral.InsertMicrodrive(i, image, _driveWritable[i]);
        ApplyJoysticksUnsafe();
        SelectedProfile = profile; TotalCycles = 0; BreakpointHit = false; _frameVersion++;
    }
    private static SinclairQlMachine CreateMachine(SinclairQlProfile profile, Func<string, string?> findRom, out bool hasRom)
    {
        hasRom = TryReadRom(findRom, profile, out byte[]? data);
        byte[] rom = hasRom ? data! : new byte[SinclairQlBus.RomLength];
        return SinclairQlMachine.Create(profile, rom);
    }
    private SinclairQlMachine CreateMachine(SinclairQlProfile profile, out bool hasRom) => CreateMachine(profile, _findRom, out hasRom);
    private static bool TryReadRom(Func<string, string?> findRom, SinclairQlProfile profile, out byte[]? bytes)
    {
        bytes = null; try { if (findRom(profile.RomFileName) is { } path && new FileInfo(path).Length == SinclairQlBus.RomLength) bytes = File.ReadAllBytes(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return bytes is not null;
    }
    private static string? FindLocalRom(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string path = Path.Combine(directory.FullName, "roms", "sinclairql", fileName);
            if (File.Exists(path)) return path;
            directory = directory.Parent;
        }
        return null;
    }
}
