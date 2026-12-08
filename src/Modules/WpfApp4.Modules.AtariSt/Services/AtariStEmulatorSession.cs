using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.AtariSt;
using WpfApp4.Services;

namespace WpfApp4.Modules.AtariSt.Services;

public sealed record AtariStSaveState(int Version, string ProfileId, long TotalCycles, AtariStMachineSnapshot Machine,
    string? DiskPath, bool DiskWritable, string? DiskExtension, byte[]? DiskContents);

public sealed class AtariStEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private static readonly string[] RomFileNames = ["etos192k.img", "etos192.img", "tos104.img"];
    private readonly Lock _sync = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly Func<string, string?> _findRom;
    private readonly ILocalizationService _localization;
    private readonly WavStreamRecorder _wavRecorder = new();
    private AtariStProfile _profile = AtariStProfile.All[0];
    private AtariStMachine _machine;
    private AtariStDiskImage? _disk;
    private string? _diskPath;
    private string? _diskExtension;
    private bool _diskWritable;
    private MediaFileVersion? _diskVersion;
    private long _frameVersion;

    public AtariStEmulatorSession(ILocalizationService localization) : this(localization, FindLocalRom) { }
    internal AtariStEmulatorSession(ILocalizationService localization, Func<string, string?> findRom)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _findRom = findRom ?? throw new ArgumentNullException(nameof(findRom));
        _machine = CreateMachine(_profile);
        Profiles = [.. AtariStProfile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
        MediaLocks.Register(this);
    }

    public int FrameWidth => AtariStShifter.Width;
    public int FrameHeight => AtariStShifter.Height;
    public int FramesPerSecond => _profile.IsMono ? 71 : 50;
    public int ClockHz => _profile.CpuClockHz;
    public string CpuArchitecture => "Motorola 68000";
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _profile.Id;
    public string? LastError { get; private set; }
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public int AudioSampleRate => _machine.Bus.SampleRate;
    public string? MountedDiskPath => _diskPath;
    public IReadOnlyList<MediaUse> MediaInUse
    {
        get { lock (_sync) return _diskPath is null ? [] : [new MediaUse("disk-0", _diskPath, _diskWritable)]; }
    }

    public bool SelectProfile(string profileId)
    {
        AtariStProfile? profile = AtariStProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return false;
        lock (_sync) { _profile = profile; _machine = CreateMachine(profile); if (_disk is not null) _machine.Dma.Insert(_disk); TotalCycles = 0; BreakpointHit = false; _frameVersion++; }
        return true;
    }
    public void PowerCycle() { lock (_sync) { _machine = CreateMachine(_profile); if (_disk is not null) _machine.Dma.Insert(_disk); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }
    public void Reset() { lock (_sync) { _machine.Reset(); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            long budget = _profile.CpuClockHz / FramesPerSecond;
            long cycles = 0;
            while (cycles < budget)
            {
                long step = _breakpoints.Count == 0 ? _machine.Machine.Run(budget - cycles, CancellationToken.None).CyclesExecuted : _machine.Machine.RunInstruction();
                if (step <= 0) break;
                cycles += step;
                BreakpointHit = _breakpoints.Contains((ushort)_machine.Machine.Cpu.ProgramCounter);
                if (BreakpointHit) break;
            }
            TotalCycles += cycles; _frameVersion++;
            return BreakpointHit;
        }
    }
    public void StepInstruction() { lock (_sync) { TotalCycles += _machine.Machine.RunInstruction(); _frameVersion++; } }
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            foreach (char character in text)
            {
                if (!TryMapKey(character, out byte code, out bool shift)) return false;
                if (shift) _machine.Ikbd.SendKey(0x2A, true);
                _machine.Ikbd.SendKey(code, true); _machine.Ikbd.SendKey(code, false);
                if (shift) _machine.Ikbd.SendKey(0x2A, false);
            }
            return true;
        }
    }
    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("Atari ST frame must be 640x400.", nameof(bgra));
        lock (_sync) { if (lastVersion == _frameVersion) return false; _machine.CopyFrameTo(bgra); lastVersion = _frameVersion; return true; }
    }
    public int ReadAudioSamples(Span<short> destination)
    {
        AtariStBus source;
        lock (_sync) source = _machine.Bus;
        int read = source.ReadSamples(destination);
        if (read > 0 && _wavRecorder.IsRecording) _wavRecorder.WriteSamples(destination[..read]);
        return read;
    }
    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);
    public string? StopWavRecording() => _wavRecorder.Stop();
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        string.Join("  ", registers.Where(register => register.Name is "PC" or "SR").Select(register => $"{register.Name}={register.Value:X8}"));

    public byte[] SaveState()
    {
        lock (_sync)
        {
            byte[]? image = _disk?.Export(_diskExtension ?? ".st");
            return JsonSerializer.SerializeToUtf8Bytes(new AtariStSaveState(SaveStateVersion, _profile.Id, TotalCycles, _machine.Capture(), _diskPath, _diskWritable, _diskExtension, image));
        }
    }
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes) throw new InvalidDataException("Atari ST save state is too large.");
        AtariStSaveState? state = JsonSerializer.Deserialize<AtariStSaveState>(data);
        AtariStProfile? profile = state is null ? null : AtariStProfile.All.FirstOrDefault(candidate => candidate.Id == state.ProfileId);
        if (state is not { Version: SaveStateVersion, Machine: not null } || profile is null || state.TotalCycles < 0 || (state.DiskPath is null) != (state.DiskContents is null))
            throw new InvalidDataException("Not an Atari ST save state.");
        AtariStMachine machine = CreateMachine(profile); machine.Restore(state.Machine);
        AtariStDiskImage? disk = state.DiskContents is null ? null : AtariStDiskImage.Open(state.DiskContents, state.DiskExtension ?? ".st", state.DiskWritable);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (state.DiskPath is not null) MediaLocks.Claim(this, "disk-0", state.DiskPath, state.DiskWritable);
            EjectDiskUnsafe();
            if (state.DiskPath is not null)
            {
                machine.Dma.Insert(disk!);
            }
            _profile = profile; _machine = machine; _disk = disk; _diskPath = state.DiskPath; _diskExtension = state.DiskExtension;
            _diskWritable = state.DiskWritable; _diskVersion = _diskPath is not null && _diskWritable ? MediaFileVersion.Of(_diskPath) : null;
            TotalCycles = state.TotalCycles; BreakpointHit = false; _frameVersion++;
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            List<CpuRegisterSnapshot> result = [new("PC", (uint)cpu.GetRegister("PC"), 24), new("SR", (uint)cpu.GetRegister("SR"), 16)];
            for (int i = 0; i < 8; i++) { result.Add(new($"D{i}", (uint)cpu.GetRegister($"D{i}"), 32)); result.Add(new($"A{i}", (uint)cpu.GetRegister($"A{i}"), 32)); }
            return result;
        }
    }
    public byte[] ReadMemory(ushort address, int length) { ArgumentOutOfRangeException.ThrowIfNegative(length); lock (_sync) { byte[] result = new byte[length]; for (int i = 0; i < length; i++) result[i] = _machine.Bus.Read((ushort)(address + i)); return result; } }
    public string DisassembleAt(ushort address, int instructionCount) { lock (_sync) return Disassembler68000.Disassemble(address, instructionCount, a => _machine.Bus.Read(a), (ushort)_machine.Machine.Cpu.ProgramCounter, _breakpoints.Select(static item => (uint)item).ToHashSet()); }
    public bool ToggleBreakpoint(ushort address) { lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<ushort> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }

    public void SetJoystick(int port, JoystickButtons buttons) { lock (_sync) _machine.Ikbd.SetJoystick(port, buttons); }
    public JoystickButtons GetJoystick(int port) { lock (_sync) return _machine.Ikbd.GetJoystick(port); }
    public bool SetMouse(int deltaX, int deltaY, bool leftButton, bool rightButton = false)
    {
        lock (_sync)
        {
            _machine.Ikbd.MouseButtons(leftButton, rightButton);
            MoveMouseUnsafe(deltaX, deltaY);
            return true;
        }
    }
    /// <summary>
    /// Puts the guest pointer on a pixel of the 640x400 picture with relative motion only: into the bottom-right corner,
    /// where GEM stops it, then back. The bottom right is used because passing the top would open menus.
    /// </summary>
    public void PointMouseAt(double pictureX, double pictureY)
    {
        lock (_sync)
        {
            var scale = PixelsPerMouseCount(_machine.Shifter.Resolution);
            int width = FrameWidth / scale.X, height = FrameHeight / scale.Y;
            MoveMouseUnsafe(width, height);
            MoveMouseUnsafe(Math.Clamp((int)(pictureX / scale.X), 0, width - 1) - (width - 1), Math.Clamp((int)(pictureY / scale.Y), 0, height - 1) - (height - 1));
        }
    }
    // One IKBD packet carries a signed byte per axis.
    private void MoveMouseUnsafe(int deltaX, int deltaY)
    {
        while (deltaX != 0 || deltaY != 0)
        {
            int x = Math.Clamp(deltaX, -127, 127), y = Math.Clamp(deltaY, -127, 127);
            _machine.Ikbd.MouseMove(x, y);
            deltaX -= x; deltaY -= y;
        }
    }
    /// <summary>Pixels of the 640x400 picture per mouse count in the current shifter resolution.</summary>
    public (int X, int Y) MousePixelScale { get { lock (_sync) return PixelsPerMouseCount(_machine.Shifter.Resolution); } }
    internal static (int X, int Y) PixelsPerMouseCount(int resolution) => resolution switch { 0 => (2, 2), 1 => (1, 2), _ => (1, 1) };
    public bool InsertDisk(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                bool writable = !new FileInfo(path).IsReadOnly;
                MediaLocks.Claim(this, "disk-0", path, writable);
                AtariStDiskImage disk = AtariStDiskImage.Open(path, writable);
                EjectDiskUnsafe();
                _machine.Dma.Insert(disk); _disk = disk; _diskPath = Path.GetFullPath(path); _diskExtension = Path.GetExtension(path); _diskWritable = writable;
                _diskVersion = writable ? MediaFileVersion.Of(path) : null; LastError = null; return true;
            }
            catch (MediaInUseException)
            { LastError = MediaInUseException.MessageKey; return false; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            { LastError = exception.Message; return false; }
        }
    }
    public bool EjectDisk() { lock (MediaLocks.Sync) lock (_sync) { try { EjectDiskUnsafe(); LastError = null; return true; } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; return false; } } }
    public void Dispose() { lock (MediaLocks.Sync) lock (_sync) { try { EjectDiskUnsafe(); } finally { MediaLocks.Unregister(this); _wavRecorder.Dispose(); } } }

    private void EjectDiskUnsafe()
    {
        if (_disk is { Dirty: true, IsWritable: true } && _diskPath is not null && _diskVersion is not null)
        {
            string path = _diskVersion.PathToWrite(_diskPath); File.WriteAllBytes(path, _disk.Export(_diskExtension ?? ".st")); _diskVersion.Wrote(_diskPath, path); _diskVersion = MediaFileVersion.Of(path); _diskPath = path; _disk.MarkSaved();
        }
        _machine.Dma.Eject(); _disk = null; _diskPath = null; _diskExtension = null; _diskWritable = false; _diskVersion = null;
    }

    private AtariStMachine CreateMachine(AtariStProfile profile)
    {
        byte[] rom = new byte[AtariStProfile.TosRomBytes];
        foreach (string name in RomFileNames)
        {
            try { if (_findRom(name) is { } path && new FileInfo(path).Length == rom.Length) { rom = File.ReadAllBytes(path); break; } }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return AtariStMachine.Create(profile, rom);
    }
    public bool HasRom => RomFileNames.Any(name => _findRom(name) is { } path && File.Exists(path) && new FileInfo(path).Length == AtariStProfile.TosRomBytes);
    private static string? FindLocalRom(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null) { string path = Path.Combine(directory.FullName, "roms", "atarist", fileName); if (File.Exists(path)) return path; directory = directory.Parent; }
        return null;
    }
    private static bool TryMapKey(char input, out byte code, out bool shift)
    {
        shift = char.IsUpper(input); char value = char.ToLowerInvariant(input);
        if (value is >= 'a' and <= 'z')
        {
            ReadOnlySpan<byte> codes = [0x1E,0x30,0x2E,0x20,0x12,0x21,0x22,0x23,0x17,0x24,0x25,0x26,0x32,0x31,0x18,0x19,0x10,0x13,0x1F,0x14,0x16,0x2F,0x11,0x2D,0x15,0x2C];
            code = codes[value - 'a']; return true;
        }
        if (value is >= '1' and <= '9') { code = (byte)(0x02 + value - '1'); return true; }
        code = value switch { '0' => 0x0B, ' ' => 0x39, '\r' or '\n' => 0x1C, '\b' => 0x0E, '\t' => 0x0F, _ => 0xFF };
        return code != 0xFF;
    }
}
