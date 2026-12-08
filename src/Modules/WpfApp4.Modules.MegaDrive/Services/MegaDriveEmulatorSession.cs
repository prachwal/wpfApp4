using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.MegaDrive;
using WpfApp4.Services;

namespace WpfApp4.Modules.MegaDrive.Services;

public sealed record MegaDriveSaveState(int Version, string ProfileId, long TotalCycles,
    MegaDriveMachineSnapshot Machine, string? CartridgePath, byte[]? CartridgeImage);

public sealed class MegaDriveEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private readonly Lock _sync = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly ILocalizationService _localization;
    private readonly WavStreamRecorder _wavRecorder = new();
    private MegaDriveProfile _profile = MegaDriveProfile.All[0];
    private MegaDriveMachine _machine;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private long _frameVersion;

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
        get { lock (_sync) return _cartridgePath is null ? [] : [new MediaUse("cartridge", _cartridgePath, false)]; }
    }

    public bool SelectProfile(string profileId)
    {
        MegaDriveProfile? profile = MegaDriveProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return false;
        lock (_sync)
        {
            _profile = profile;
            _machine = MegaDriveMachine.Create(profile, _cartridgeImage);
            TotalCycles = 0; BreakpointHit = false; _frameVersion++;
        }
        return true;
    }

    public void PowerCycle()
    {
        lock (_sync) { _machine = MegaDriveMachine.Create(_profile, _cartridgeImage); TotalCycles = 0; BreakpointHit = false; _frameVersion++; }
    }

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
            if (state.CartridgePath is not null) MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
            _profile = profile; _machine = machine; _cartridgePath = state.CartridgePath;
            _cartridgeImage = state.CartridgeImage is null ? null : (byte[])state.CartridgeImage.Clone();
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

    public byte[] ReadMemory(ushort address, int length) { ArgumentOutOfRangeException.ThrowIfNegative(length); lock (_sync) { byte[] result = new byte[length]; for (int i = 0; i < length; i++) result[i] = _machine.Bus.ReadByte((uint)(address + i), M68kFunctionCode.UserData); return result; } }
    public string DisassembleAt(ushort address, int instructionCount) { lock (_sync) return Disassembler68000.Disassemble(address, instructionCount, a => _machine.Bus.ReadByte(a, M68kFunctionCode.UserProgram), (ushort)_machine.Machine.Cpu.ProgramCounter, _breakpoints.Select(static item => (uint)item).ToHashSet()); }
    public bool ToggleBreakpoint(ushort address) { lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<ushort> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) => string.Join("  ", registers.Where(register => register.Name is "PC" or "SR").Select(register => $"{register.Name}={register.Value:X8}"));

    public void SetJoystick(int port, ushort buttons)
    {
        lock (_sync)
        {
            if (port == 1) _machine.Bus.Port1.Buttons = buttons;
            else if (port == 2) _machine.Bus.Port2.Buttons = buttons;
        }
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
            if (image.Length < 8 || image.Length > MegaDriveBus.CartridgeEnd || (image.Length & 1) != 0)
                throw new InvalidDataException("Cartridge image must be an even-length raw ROM between 8 bytes and 4 MiB.");
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "cartridge", fullPath, false);
                _machine.Bus.InsertCartridge(image); _machine.Reset(); _cartridgeImage = image; _cartridgePath = fullPath; LastError = null; _frameVersion++;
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
        { _machine.Bus.EjectCartridge(); _cartridgeImage = null; _cartridgePath = null; LastError = null; _frameVersion++; }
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
    public void Dispose() { lock (MediaLocks.Sync) lock (_sync) { MediaLocks.Unregister(this); _wavRecorder.Dispose(); } }
}
