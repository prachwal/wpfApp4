using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.SinclairQl;
using WpfApp4.Services;

namespace WpfApp4.Modules.SinclairQl.Services;

public sealed record SinclairQlSaveState(int Version, string ProfileId, long TotalCycles, SinclairQlMachineSnapshot Machine, string?[] MediaPaths);

/// <summary>Scoped QL host session. Local ROMs are read from roms/sinclairql; absent firmware leaves a blank ROM for hardware tests.</summary>
public sealed class SinclairQlEmulatorSession : IRasterMachineSession, IEmulatorMicrodriveController, IMediaHolder, IDisposable
{
    public const int FramesPerSecond = 50;
    private const int SaveStateVersion = 1;
    private const long MaxStateFileBytes = 4 * 1024 * 1024;
    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly QlMicrodriveImage?[] _driveImages = new QlMicrodriveImage?[2];
    private readonly string?[] _drivePaths = new string?[2];
    private readonly MediaFileVersion?[] _driveVersions = new MediaFileVersion?[2];
    private readonly bool[] _driveChanged = new bool[2];
    private SinclairQlMachine _machine;
    private long _frameVersion;

    public SinclairQlEmulatorSession() : this(FindLocalRom) { }

    internal SinclairQlEmulatorSession(Func<string, string?> findRom)
    {
        ArgumentNullException.ThrowIfNull(findRom);
        _findRom = findRom;
        SelectedProfile = SinclairQlProfile.All[0];
        _machine = CreateMachine(SelectedProfile);
        MediaLocks.Register(this);
    }

    private readonly Func<string, string?> _findRom;
    public SinclairQlProfile SelectedProfile { get; private set; }
    public bool HasRom => TryReadRom(SelectedProfile, out _);
    public int FrameWidth => Zx8301Video.Width;
    public int FrameHeight => Zx8301Video.Height;
    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;
    public int ClockHz => SinclairQlProfile.CpuClockHz;
    public string CpuArchitecture => "Motorola 68008-compatible (68000 core)";
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public string SelectedProfileId => SelectedProfile.Id;
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } = [.. SinclairQlProfile.All.Select(p => new EmulatorProfileInfo(p.Id, p.DisplayName))];
    public IReadOnlyList<EmulatorMicrodrive> Microdrives
    {
        get { lock (_sync) return [.. Enumerable.Range(0, 2).Select(i => new EmulatorMicrodrive(i, _drivePaths[i] is null ? null : Path.GetFileName(_drivePaths[i]), 0, _machine.Peripheral.IsMicrodriveMotorOn, _machine.Peripheral.IsMicrodriveWriteProtected(i), _driveChanged[i]))]; }
    }
    public string? MicrodriveError { get; private set; }
    public IReadOnlyList<MediaUse> MediaInUse
    {
        get { lock (_sync) return [.. Enumerable.Range(0, 2).Where(i => _drivePaths[i] is not null).Select(i => new MediaUse($"mdv{i + 1}", _drivePaths[i]!, true))]; }
    }

    public bool SelectProfile(string profileId)
    {
        if (SinclairQlProfile.FindById(profileId) is not { } profile) return false;
        lock (_sync) { ReplaceMachine(profile); return true; }
    }
    public void PowerCycle() { lock (_sync) ReplaceMachine(SelectedProfile); }
    public void Reset() { lock (_sync) { _machine.Reset(); TotalCycles = 0; _frameVersion++; } }
    public bool StepFrame()
    {
        lock (_sync)
        {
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
                BreakpointHit = _breakpoints.Contains((ushort)_machine.Machine.Cpu.ProgramCounter);
            }
            TotalCycles += executed;
            _frameVersion++;
            return BreakpointHit;
        }
    }
    public void StepInstruction() { lock (_sync) { TotalCycles += _machine.Machine.RunInstruction(); _frameVersion++; } }
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync) { foreach (char c in text) if (c <= 0xFF) _machine.Ipc.EnqueueKey((byte)c); return text.Length > 0; }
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
        SinclairQlMachine machine = CreateMachine(profile);
        machine.Restore(state.Machine);
        lock (_sync)
        {
            _machine = machine; SelectedProfile = profile; TotalCycles = state.TotalCycles; BreakpointHit = false;
            for (int i = 0; i < 2; i++)
            {
                _driveImages[i] = machine.Peripheral.GetMicrodriveImage(i);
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
    public byte[] ReadMemory(ushort address, int length) { ArgumentOutOfRangeException.ThrowIfNegative(length); lock (_sync) { byte[] result = new byte[length]; for (int i = 0; i < length; i++) result[i] = _machine.Bus.Read((uint)(ushort)(address + i)); return result; } }
    public string DisassembleAt(ushort address, int instructionCount) { lock (_sync) return Disassembler68000.Disassemble(address, instructionCount, a => _machine.Bus.Read(a), (ushort)_machine.Machine.Cpu.ProgramCounter, _breakpoints); }
    public bool ToggleBreakpoint(ushort address) { lock (_sync) { uint value = address; if (_breakpoints.Add(value)) return true; _breakpoints.Remove(value); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<ushort> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order().Select(static address => (ushort)address)]; }
    public bool InsertMicrodriveCartridge(int index, string filePath)
    {
        if (index is < 0 or > 1 || !File.Exists(filePath) || !string.Equals(Path.GetExtension(filePath), ".mdv", StringComparison.OrdinalIgnoreCase)) return FailMedia("Invalid .mdv file or drive index.");
        try
        {
            MediaFileVersion version = MediaFileVersion.Of(filePath);
            byte[] data = File.ReadAllBytes(filePath); QlMicrodriveImage image = QlMicrodriveImage.Parse(data);
            lock (MediaLocks.Sync) lock (_sync)
            {
                MediaLocks.Claim(this, $"mdv{index + 1}", filePath, true);
                _machine.Peripheral.EjectMicrodrive(index);
                _machine.Peripheral.InsertMicrodrive(index, image, true);
                _driveImages[index] = image; _drivePaths[index] = Path.GetFullPath(filePath); _driveVersions[index] = version; _driveChanged[index] = false;
            }
            MicrodriveError = null; return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return FailMedia(ex.Message); }
    }
    public bool EjectMicrodriveCartridge(int index) { if (index is < 0 or > 1) return FailMedia("Invalid Microdrive index."); if (_driveChanged[index] && !SaveMicrodriveCartridge(index)) return false; lock (MediaLocks.Sync) lock (_sync) { _machine.Peripheral.EjectMicrodrive(index); _driveImages[index] = null; _drivePaths[index] = null; _driveVersions[index] = null; _driveChanged[index] = false; } return true; }
    public bool CreateMicrodriveCartridge(int index, string filePath)
    {
        if (index is < 0 or > 1 || File.Exists(filePath)) return FailMedia("Cannot create Microdrive image.");
        try { using (FileStream stream = new(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(new byte[QlMicrodriveImage.StreamLength]); return InsertMicrodriveCartridge(index, filePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return FailMedia(ex.Message); }
    }
    public bool SaveMicrodriveCartridge(int index)
    {
        if (index is < 0 or > 1 || _drivePaths[index] is not { } path || _driveVersions[index] is not { } version) return FailMedia("No Microdrive image to save.");
        try
        {
            lock (_sync)
            {
                byte[] bytes = _machine.Peripheral.Capture().DriveStreams[index] ?? _driveImages[index]!.CopyStream();
                string destination = version.PathToWrite(path); string temp = destination + ".tmp";
                File.WriteAllBytes(temp, bytes); File.Move(temp, destination, true); version.Wrote(path, destination);
                _drivePaths[index] = destination; _driveChanged[index] = false;
            }
            MicrodriveError = null; return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return FailMedia(ex.Message); }
    }
    public bool SetMicrodriveWriteProtection(int index, bool writeProtected)
    {
        if (index is < 0 or > 1 || _driveImages[index] is null) return false;
        lock (_sync) _machine.Peripheral.SetMicrodriveWritable(index, !writeProtected);
        return true;
    }
    public void Dispose() => MediaLocks.Unregister(this);

    private bool FailMedia(string error) { MicrodriveError = error; return false; }
    private void ReplaceMachine(SinclairQlProfile profile)
    {
        _machine = CreateMachine(profile);
        for (int i = 0; i < 2; i++) if (_driveImages[i] is { } image) _machine.Peripheral.InsertMicrodrive(i, image, true);
        SelectedProfile = profile; TotalCycles = 0; BreakpointHit = false; _frameVersion++;
    }
    private SinclairQlMachine CreateMachine(SinclairQlProfile profile)
    {
        byte[] rom = TryReadRom(profile, out byte[]? data) ? data! : new byte[SinclairQlBus.RomLength];
        SinclairQlMachine machine = SinclairQlMachine.Create(profile, rom);
        machine.Peripheral.MicrodriveWritten += index => _driveChanged[index] = true;
        return machine;
    }
    private bool TryReadRom(SinclairQlProfile profile, out byte[]? bytes)
    {
        bytes = null; try { if (_findRom(profile.RomFileName) is { } path && new FileInfo(path).Length == SinclairQlBus.RomLength) bytes = File.ReadAllBytes(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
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
