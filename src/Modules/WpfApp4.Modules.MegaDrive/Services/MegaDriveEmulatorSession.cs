using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Machines.MegaDrive;
using WpfApp4.Services;

namespace WpfApp4.Modules.MegaDrive.Services;

public sealed record MegaDriveSaveState(int Version, string ProfileId, long TotalCycles,
    MegaDriveMachineSnapshot Machine, string? CartridgePath, byte[]? CartridgeImage);

public sealed class MegaDriveEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IMachineDebugTargetSession, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly HashSet<uint> _z80Breakpoints = [];
    private static readonly IReadOnlyList<MachineDebugTarget> DebugTargetList = [new("68000", "68000"), new("Z80", "Z80")];
    private string _selectedDebugTargetId = "68000";
    private readonly ILocalizationService _localization;
    private readonly WavStreamRecorder _wavRecorder = new();
    private MegaDriveProfile _profile = MegaDriveProfile.All[0];
    private MegaDriveMachine _machine;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private long _frameVersion;
    private string? _sramPath; // battery file beside the ROM; a conflict copy once the original was changed outside
    private MediaFileVersion? _sramVersion;
    private int _sramDirtyFrames;

    public MegaDriveEmulatorSession(ILocalizationService localization)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _machine = MegaDriveMachine.Create(_profile);
        Profiles = [.. MegaDriveProfile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
        MediaLocks.Register(this);
    }

    public int FrameWidth => MegaDriveVdp.Width;
    public int FrameHeight => MegaDriveVdp.Height;
    public int FramesPerSecond => (int)Math.Round(_profile.FramesPerSecond);
    public int ClockHz => _profile.CpuClockHz;
    public string CpuArchitecture => "Motorola 68000 + Zilog Z80";
    public uint MaximumDebugAddress => 0xFF_FFFF;
    public IReadOnlyList<MachineDebugTarget> DebugTargets => DebugTargetList;
    public string SelectedDebugTargetId { get { lock (_sync) return _selectedDebugTargetId; } }
    public uint SelectedMaximumDebugAddress { get { lock (_sync) return _selectedDebugTargetId == "Z80" ? 0xFFFF : MaximumDebugAddress; } }
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _profile.Id;
    public string? LastError { get; private set; }
    public string? CartridgePath => _cartridgePath;
    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgeImage is not null; } }
    public int AudioSampleRate => _machine.Clock.SampleRate;
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                if (_cartridgePath is null) return [];
                return _sramPath is null ? [new MediaUse("cartridge", _cartridgePath, false)]
                    : [new MediaUse("cartridge", _cartridgePath, false), new MediaUse("sram", _sramPath, true)];
            }
        }
    }

    public bool SelectProfile(string profileId)
    {
        MegaDriveProfile? profile = MegaDriveProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return false;
        lock (_sync)
        {
            _profile = profile;
            RecreateMachineUnsafe(profile);
            TotalCycles = 0; BreakpointHit = false; _frameVersion++;
        }
        return true;
    }

    public void PowerCycle()
    {
        lock (_sync) { RecreateMachineUnsafe(_profile); TotalCycles = 0; BreakpointHit = false; _frameVersion++; }
    }

    public void Reset() { lock (_sync) { _machine.Reset(); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }

    public bool StepFrame()
    {
        Func<int, ushort>? perPort = HostGamepadForPort;
        ushort pad1 = perPort is not null ? perPort(1) : (ushort)0;
        ushort pad2 = perPort is not null ? perPort(2) : (ushort)0;
        lock (_sync)
        {
            if (perPort is not null)
            {
                _gamepadButtons[0] = pad1;
                _gamepadButtons[1] = pad2;
                ApplyJoysticksUnsafe();
            }

            BreakpointHit = false;
            long budget = _profile.CpuClockHz / FramesPerSecond;
            long cycles = 0;
            while (cycles < budget)
            {
                long step = _breakpoints.Count == 0 && _z80Breakpoints.Count == 0 ? _machine.Machine.Run(budget - cycles, CancellationToken.None).CyclesExecuted : _machine.Machine.RunInstruction();
                if (step <= 0) break;
                cycles += step;
                bool mainBreakpoint = _breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter);
                bool z80Breakpoint = _z80Breakpoints.Contains(_machine.Clock.Z80.ProgramCounter);
                BreakpointHit = mainBreakpoint || z80Breakpoint;
                if (BreakpointHit) _selectedDebugTargetId = z80Breakpoint ? "Z80" : "68000";
                if (BreakpointHit) break;
            }
            TotalCycles += cycles; _frameVersion++;
            if (_sramPath is not null && _machine.Bus.SramDirty && ++_sramDirtyFrames >= 2 * FramesPerSecond) FlushSramUnsafe();
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            if (_selectedDebugTargetId == "Z80")
            {
                long z80Cycles = _machine.Clock.Z80.TotalCycles;
                for (int attempt = 0; attempt < 256 && z80Cycles == _machine.Clock.Z80.TotalCycles; attempt++)
                    TotalCycles += _machine.Machine.RunInstruction();
            }
            else TotalCycles += _machine.Machine.RunInstruction();
            _frameVersion++;
        }
    }
    public bool TypeText(string text) { ArgumentNullException.ThrowIfNull(text); return false; }
    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("Mega Drive frame must be 320x240.", nameof(bgra));
        lock (_sync) { if (lastVersion == _frameVersion) return false; _machine.CopyFrameTo(bgra); lastVersion = _frameVersion; return true; }
    }

    public byte[] SaveState()
    {
        lock (_sync) return JsonSerializer.SerializeToUtf8Bytes(new MegaDriveSaveState(SaveStateVersion, _profile.Id,
            TotalCycles, _machine.Capture(), _cartridgePath, _cartridgeImage is null ? null : (byte[])_cartridgeImage.Clone()));
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes) throw new InvalidDataException("Mega Drive save state is too large.");
        MegaDriveSaveState? state = JsonSerializer.Deserialize<MegaDriveSaveState>(data);
        MegaDriveProfile? profile = state is null ? null : MegaDriveProfile.All.FirstOrDefault(candidate => candidate.Id == state.ProfileId);
        if (state is not { Version: SaveStateVersion, Machine: not null } || profile is null || state.TotalCycles < 0 || (state.CartridgePath is null) != (state.CartridgeImage is null))
            throw new InvalidDataException("Not a Mega Drive save state.");
        MegaDriveMachine machine = MegaDriveMachine.Create(profile, state.CartridgeImage);
        machine.Restore(state.Machine);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            string? statePath = SramFileFor(state.CartridgeImage, state.CartridgePath);
            if (state.CartridgePath is not null) MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
            if (statePath is not null) MediaLocks.Claim(this, "sram", statePath, true);
            FlushSramUnsafe();
            _profile = profile; _machine = machine; _cartridgePath = state.CartridgePath;
            _sramPath = statePath; _sramVersion = statePath is null ? null : ReadSramFile(statePath, MegaDriveBus.SramLength(state.CartridgeImage!), out _); _sramDirtyFrames = 0;
            _cartridgeImage = state.CartridgeImage is null ? null : (byte[])state.CartridgeImage.Clone();
            TotalCycles = state.TotalCycles; BreakpointHit = false; _frameVersion++;
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            if (_selectedDebugTargetId == "Z80")
            {
                CpuZ80 z80 = _machine.Clock.Z80;
                return
                [
                    new("AF", (uint)z80.GetRegister("AF"), 16), new("BC", (uint)z80.GetRegister("BC"), 16),
                    new("DE", (uint)z80.GetRegister("DE"), 16), new("HL", (uint)z80.GetRegister("HL"), 16),
                    new("SP", (uint)z80.GetRegister("SP"), 16), new("PC", (uint)z80.GetRegister("PC"), 16),
                    new("AF'", (uint)z80.GetRegister("AF'"), 16), new("BC'", (uint)z80.GetRegister("BC'"), 16),
                    new("DE'", (uint)z80.GetRegister("DE'"), 16), new("HL'", (uint)z80.GetRegister("HL'"), 16),
                    new("IX", (uint)z80.GetRegister("IX"), 16), new("IY", (uint)z80.GetRegister("IY"), 16),
                    new("I", (uint)z80.GetRegister("I"), 8), new("R", (uint)z80.GetRegister("R"), 8)
                ];
            }
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            List<CpuRegisterSnapshot> result = [new("PC", (uint)cpu.GetRegister("PC"), 24), new("SR", (uint)cpu.GetRegister("SR"), 16)];
            for (int i = 0; i < 8; i++) { result.Add(new($"D{i}", (uint)cpu.GetRegister($"D{i}"), 32)); result.Add(new($"A{i}", (uint)cpu.GetRegister($"A{i}"), 32)); }
            return result;
        }
    }

    public byte[] ReadMemory(uint address, int length) { ArgumentOutOfRangeException.ThrowIfNegative(length); lock (_sync) { byte[] result = new byte[length]; for (int i = 0; i < length; i++) result[i] = _selectedDebugTargetId == "Z80" ? _machine.Z80Bus.ReadDirect((address + (uint)i) & 0xFFFF) : _machine.Bus.ReadByte(address + (uint)i, M68kFunctionCode.UserData); return result; } }
    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync)
        {
            if (_selectedDebugTargetId == "Z80") return DisassemblerZ80.Disassemble(a => _machine.Z80Bus.ReadDirect(a), (ushort)address, instructionCount);
            return Disassembler68000.Disassemble(address, instructionCount, a => _machine.Bus.ReadByte(a, M68kFunctionCode.UserProgram), _machine.Machine.Cpu.ProgramCounter, _breakpoints);
        }
    }
    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            HashSet<uint> breakpoints = _selectedDebugTargetId == "Z80" ? _z80Breakpoints : _breakpoints;
            address &= SelectedMaximumDebugAddress;
            if (breakpoints.Add(address)) return true;
            breakpoints.Remove(address); return false;
        }
    }
    public void ClearBreakpoints() { lock (_sync) (_selectedDebugTargetId == "Z80" ? _z80Breakpoints : _breakpoints).Clear(); }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. (_selectedDebugTargetId == "Z80" ? _z80Breakpoints : _breakpoints).Order()]; }
    public CpuMonitorDefinition? MonitorDefinition => _selectedDebugTargetId == "Z80" ? Z80Monitor.Instance : null;
    public bool SelectDebugTarget(string id)
    {
        if (id is not ("68000" or "Z80")) return false;
        lock (_sync) _selectedDebugTargetId = id;
        return true;
    }
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) => string.Join("  ", registers.Where(register => register.Name is "PC" or "SR").Select(register => $"{register.Name}={register.Value:X8}"));

    private readonly ushort[] _remoteButtons = new ushort[2];
    private readonly ushort[] _gamepadButtons = new ushort[2];
    internal Func<int, ushort>? HostGamepadForPort { get; set; }

    public void SetJoystick(int port, ushort buttons)
    {
        if (port is < 1 or > 2) return;
        lock (_sync)
        {
            _remoteButtons[port - 1] = buttons;
            ApplyJoysticksUnsafe();
        }
    }

    internal ushort GetPortButtons(int port)
    {
        if (port is < 1 or > 2) return 0;
        lock (_sync) return port == 1 ? _machine.Bus.Port1.Buttons : _machine.Bus.Port2.Buttons;
    }

    private void ApplyJoysticksUnsafe()
    {
        _machine.Bus.Port1.Buttons = (ushort)(_remoteButtons[0] | _gamepadButtons[0]);
        _machine.Bus.Port2.Buttons = (ushort)(_remoteButtons[1] | _gamepadButtons[1]);
    }

    public bool InsertCartridge(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        try
        {
            string fullPath = Path.GetFullPath(filePath);
            string extension = Path.GetExtension(fullPath);
            if (!extension.Equals(".bin", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".md", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".gen", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Use a raw .bin, .md, or .gen cartridge image.");
            byte[] image = File.ReadAllBytes(fullPath);
            if (image.Length < 8 || image.Length > MegaDriveBus.MaxCartridgeLength || (image.Length & 1) != 0)
                throw new InvalidDataException("Cartridge image must be an even-length raw ROM between 8 bytes and 8 MiB.");
            string? sramPath = SramFileFor(image, fullPath);
            byte[]? saved = null; MediaFileVersion? sramVersion = null;
            if (sramPath is not null) sramVersion = ReadSramFile(sramPath, MegaDriveBus.SramLength(image), out saved);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                FlushSramUnsafe();
                MediaLocks.Claim(this, "cartridge", fullPath, false);
                if (sramPath is not null) MediaLocks.Claim(this, "sram", sramPath, true);
                _machine.Bus.InsertCartridge(image); _machine.Reset(); _cartridgeImage = image; _cartridgePath = fullPath; LastError = null; _frameVersion++;
                _sramPath = sramPath; _sramVersion = sramVersion; _sramDirtyFrames = 0;
                if (saved is not null) _ = _machine.Bus.LoadSram(saved);
            }
            return true;
        }
        catch (MediaInUseException) { LastError = MediaInUseException.MessageKey; return false; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        { LastError = exception.Message; return false; }
    }

    public bool EjectCartridge()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        { FlushSramUnsafe(); _machine.Bus.EjectCartridge(); _cartridgeImage = null; _cartridgePath = null; _sramPath = null; _sramVersion = null; LastError = null; _frameVersion++; }
        return true;
    }

    public int ReadAudioSamples(Span<short> destination)
    {
        MegaDriveMachine machine; lock (_sync) machine = _machine;
        int read = machine.Clock.ReadSamples(destination);
        if (read > 0 && _wavRecorder.IsRecording) _wavRecorder.WriteSamples(destination[..read]);
        return read;
    }
    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);
    public string? StopWavRecording() => _wavRecorder.Stop();
    public void Dispose() { lock (MediaLocks.Sync) lock (_sync) { FlushSramUnsafe(); MediaLocks.Unregister(this); _wavRecorder.Dispose(); } }

    /// <summary>The battery file of a cartridge that declares SRAM: its path with the extension changed to .srm.</summary>
    private static string? SramFileFor(byte[]? image, string? cartridgePath) =>
        image is not null && cartridgePath is not null && MegaDriveBus.SramLength(image) > 0 ? Path.ChangeExtension(cartridgePath, ".srm") : null;

    /// <summary>
    /// What a file of the right size holds, with the version to write against. A missing file, or one that is not this
    /// cartridge's save (wrong size), counts as unseen, so a write goes to a .conflict-* copy and never over it.
    /// </summary>
    private static MediaFileVersion ReadSramFile(string path, int length, out byte[]? data)
    {
        data = null;
        if (!File.Exists(path) || new FileInfo(path).Length != length) return MediaFileVersion.Unseen();
        MediaFileVersion version = MediaFileVersion.Of(path);
        data = File.ReadAllBytes(path);
        return version;
    }

    /// <summary>Builds a new machine for the same cartridge; the battery keeps what it held.</summary>
    private void RecreateMachineUnsafe(MegaDriveProfile profile)
    {
        FlushSramUnsafe();
        byte[]? sram = _machine.Bus.HasSram ? _machine.Bus.ReadSram() : null;
        bool dirty = _machine.Bus.SramDirty;
        _machine = MegaDriveMachine.Create(profile, _cartridgeImage);
        if (sram is not null) _ = _machine.Bus.LoadSram(sram, dirty);
    }

    /// <summary>Writes changed SRAM beside the ROM. Called with <c>_sync</c> held.</summary>
    private void FlushSramUnsafe()
    {
        if (_sramPath is not { } path || _sramVersion is not { } version || !_machine.Bus.SramDirty) return;
        _sramDirtyFrames = 0;
        try
        {
            string destination = version.PathToWrite(path); string temp = destination + ".tmp";
            File.WriteAllBytes(temp, _machine.Bus.ReadSram()); File.Move(temp, destination, true);
            version.Wrote(path, destination);
            _sramPath = destination;
            _machine.Bus.MarkSramClean();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; }
    }
}
