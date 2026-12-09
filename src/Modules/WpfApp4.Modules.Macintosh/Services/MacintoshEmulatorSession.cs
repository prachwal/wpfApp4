using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.Macintosh;
using WpfApp4.Services;

namespace WpfApp4.Modules.Macintosh.Services;

public sealed record MacintoshSaveState(int Version, string ProfileId, long TotalCycles, MacintoshMachineSnapshot Machine);

/// <summary>Scoped host session for the tested Macintosh overlay/VIA/monochrome video MVP.</summary>
public sealed class MacintoshEmulatorSession : IRasterMachineSession, IWavRecordingSession, IAudioStreamAvailability, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 8 * 1024 * 1024;
    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly Func<string, string?> _findRom;
    private readonly ILocalizationService _localization;
    private MacintoshProfile _profile;
    private MacintoshMachine _machine;
    private bool _hasRom;
    private long _frameVersion;
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly MacintoshSccSerialPort _serialPort = new();

    public MacintoshEmulatorSession(ILocalizationService localization) : this(localization, FindLocalRom) { }

    internal MacintoshEmulatorSession(ILocalizationService localization, Func<string, string?> findRom)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(findRom);
        _localization = localization; _findRom = findRom; _profile = MacintoshProfile.All[0]; _machine = CreateMachine(_profile, out _hasRom);
        Profiles = [.. MacintoshProfile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
    }

    public int FrameWidth => MacVideoAudio.Width;
    public int FrameHeight => MacVideoAudio.Height;
    public int FramesPerSecond => 60;
    public int ClockHz => MacintoshProfile.CpuClockHz;
    public string CpuArchitecture => "Motorola 68000";
    public uint MaximumDebugAddress => MacintoshBus.AddressMask;
    public int SampleRate => MacVideoAudio.AudioSampleRate;
    public bool HasAudioStream => true;
    public SerialSocket SerialSocket { get; } = new();
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public int ReadSamples(Span<short> destination)
    {
        lock (_sync)
        {
            int read = _machine.VideoAudio.ReadSamples(destination);
            if (read > 0 && _wavRecorder.IsRecording) _wavRecorder.WriteSamples(destination[..read]);
            return read;
        }
    }
    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, SampleRate);
    public string? StopWavRecording() => _wavRecorder.Stop();
    public void Dispose() { ResetSerialTransportUnsafe(); _serialPort.Dispose(); _wavRecorder.Dispose(); }
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _profile.Id;
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        string.Join("  ", registers.Where(register => register.Name is "PC" or "SR").Select(register => $"{register.Name}={register.Value:X8}"));

    public bool SelectProfile(string profileId)
    {
        MacintoshProfile? profile = MacintoshProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return false;
        lock (_sync) { ResetSerialTransportUnsafe(); _profile = profile; _machine = CreateMachine(profile, out _hasRom); TotalCycles = 0; BreakpointHit = false; _frameVersion++; return true; }
    }
    public void PowerCycle() { lock (_sync) { ResetSerialTransportUnsafe(); _machine = CreateMachine(_profile, out _hasRom); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }
    public void Reset() { lock (_sync) { ResetSerialTransportUnsafe(); _machine.Reset(); _machine.RefreshFrame(); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }
    public bool StepFrame()
    {
        lock (_sync)
        {
            ServeSerialUnsafe();
            BreakpointHit = false;
            const long frameBudget = MacintoshProfile.CpuClockHz / 60;
            long cycles = 0;
            if (_breakpoints.Count == 0)
            {
                _machine.AdvanceFrame();
                cycles = frameBudget;
            }
            else while (cycles < frameBudget)
            {
                long step = _machine.Machine.RunInstruction();
                if (step <= 0) break;
                cycles += step;
                _machine.Mouse.Advance(step);
                BreakpointHit = _breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter);
                if (BreakpointHit) break;
            }
            TotalCycles += cycles;
            if (_breakpoints.Count != 0) _machine.RefreshFrame();
            _frameVersion++;
            return BreakpointHit;
        }
    }
    public void StepInstruction() { lock (_sync) { ServeSerialUnsafe(); long step = _machine.Machine.RunInstruction(); TotalCycles += step; _machine.Mouse.Advance(step); _machine.RefreshFrame(); _frameVersion++; } }
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync) return _machine.Keyboard.TypeText(text);
    }
    public bool SetMouse(int deltaX, int deltaY, bool leftButton)
    {
        lock (_sync) { _machine.Mouse.Move(deltaX, deltaY); _machine.Mouse.SetButtons(leftButton); return true; }
    }
    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("Frame must be 512x342.", nameof(bgra));
        lock (_sync) { if (lastVersion == _frameVersion) return false; _machine.CopyFrameTo(bgra); lastVersion = _frameVersion; return true; }
    }
    public byte[] SaveState()
    {
        lock (_sync) return JsonSerializer.SerializeToUtf8Bytes(new MacintoshSaveState(SaveStateVersion, _profile.Id, TotalCycles, _machine.Capture()));
    }
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes) throw new InvalidDataException("Macintosh save state is too large.");
        MacintoshSaveState? state = JsonSerializer.Deserialize<MacintoshSaveState>(data);
        MacintoshProfile? profile = state is null ? null : MacintoshProfile.All.FirstOrDefault(candidate => candidate.Id == state.ProfileId);
        if (state is not { Version: SaveStateVersion, Machine: not null } || profile is null || state.TotalCycles < 0) throw new InvalidDataException("Not a Macintosh save state.");
        MacintoshMachine machine = CreateMachine(profile, out bool hasRom);
        machine.Restore(state.Machine);
        lock (_sync) { ResetSerialTransportUnsafe(); _profile = profile; _machine = machine; _hasRom = hasRom; TotalCycles = state.TotalCycles; BreakpointHit = false; _frameVersion++; }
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
    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync) { byte[] result = new byte[length]; for (int i = 0; i < length; i++) result[i] = _machine.Bus.Read(address + (uint)i); return result; }
    }
    public string DisassembleAt(uint address, int instructionCount)
    { lock (_sync) return Disassembler68000.Disassemble(address, instructionCount, a => _machine.Bus.Read(a), _machine.Machine.Cpu.ProgramCounter, _breakpoints); }
    public bool ToggleBreakpoint(uint address) { lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }

    private MacintoshMachine CreateMachine(MacintoshProfile profile, out bool hasRom)
    {
        hasRom = TryReadRom(profile, out byte[]? bytes);
        byte[] rom = hasRom ? bytes! : new byte[profile.RomBytes];
        return MacintoshMachine.Create(profile, rom);
    }
    internal MacintoshMachine Machine { get { lock (_sync) return _machine; } }
    private void ServeSerialUnsafe()
    {
        if (SerialSocket.Link?.AttachedId is null)
        {
            SerialSocket.Serve((object?)null, _ => static () => { }, _ => false);
            _serialPort.Unbind();
            return;
        }
        _serialPort.Bind(_machine);
        _serialPort.WirePlug = SerialSocket.Link.AttachedPeripheral<ISerialWirePlug>() is not null;
        SerialSocket.Serve(_serialPort,
            receive => { _serialPort.FarReceived += receive; return () => _serialPort.FarReceived -= receive; },
            _serialPort.TrySendToComputer);
        _serialPort.PumpReceiveQueue();
    }
    private void ResetSerialTransportUnsafe()
    {
        SerialSocket.Serve((object?)null, _ => static () => { }, _ => false);
        _serialPort.Unbind();
    }
    public bool HasRom { get { lock (_sync) return _hasRom; } }
    private bool TryReadRom(MacintoshProfile profile, out byte[]? bytes)
    {
        bytes = null;
        try { if (_findRom(profile.RomFileName) is { } path && new FileInfo(path).Length == profile.RomBytes) bytes = File.ReadAllBytes(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return bytes is not null;
    }
    private static string? FindLocalRom(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string path = Path.Combine(directory.FullName, "roms", "macintosh", fileName);
            if (File.Exists(path)) return path;
            directory = directory.Parent;
        }
        return null;
    }
}
