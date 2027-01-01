using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.X68000;
using WpfApp4.Services;

namespace WpfApp4.Modules.X68000.Services;

public sealed record X68000SaveState(int Version, string ProfileId, string IplRomSha256, string CgRomSha256, long TotalCycles, X68000MachineSnapshot Machine);

/// <summary>Scoped partial X68000 session. The CPU cannot advance without a valid local IPL image.</summary>
public sealed partial class X68000EmulatorSession : IRasterMachineSession, IEmulatorJoystickController, IWavRecordingSession, IMediaHolder, IEmulatorDiskDrives, IStereoAudioStreamSource, IDisposable
{
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly Func<string, string?> _findRom;
    private readonly X68000Profile _profile = X68000Profile.All[0];
    private readonly WavStreamRecorder _wavRecorder = new();
    private X68000Machine _machine;
    private bool _hasIplRom;
    private bool _hasCgRom;
    private bool _invalidIplRom;
    private bool _invalidCgRom;
    private string _iplRomSha256 = string.Empty;
    private string _cgRomSha256 = string.Empty;
    private string? _iplRomPath;
    private string? _cgRomPath;
    private long _totalCycles;
    private long _frameVersion;
    private readonly X68000SccSerialPort _serialPort = new();
    private readonly GamepadButtons[] _remoteButtons = new GamepadButtons[2];

    public X68000EmulatorSession(ILocalizationService localization) : this(localization, FindLocalRom) { }
    internal X68000EmulatorSession(ILocalizationService localization, Func<string, string?> findRom)
    {
        ArgumentNullException.ThrowIfNull(localization); _findRom = findRom ?? throw new ArgumentNullException(nameof(findRom));
        _machine = CreateMachine(out _hasIplRom, out _hasCgRom, out _invalidIplRom, out _invalidCgRom);
        MediaLocks.Register(this);
        Profiles = [.. X68000Profile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
    }
    public int FrameWidth => X68000Profile.Width;
    public int FrameHeight => X68000Profile.Height;
    public int FramesPerSecond => X68000Profile.FramesPerSecond;
    public int ClockHz => _profile.CpuClockHz;
    public string CpuArchitecture => "Motorola 68000 (10 MHz)";
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public uint MaximumDebugAddress => X68000Bus.AddressMask;
    public long TotalCycles { get { lock (_sync) return _totalCycles; } }
    public bool BreakpointHit { get; private set; }
    public bool HasIplRom => _hasIplRom;
    public bool HasCgRom => _hasCgRom;
    public string? IplRomPath { get { lock (_sync) return _iplRomPath; } }
    public string? CgRomPath { get { lock (_sync) return _cgRomPath; } }
    public bool InvalidIplRom => _invalidIplRom;
    public bool InvalidCgRom => _invalidCgRom;
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("ipl", ["x68000/iplrom.dat"]), new("character", ["x68000/cgrom.dat"])];
    public bool SystemRomExists(string path)
    {
        lock (_sync)
        {
            string? selected = Path.GetFileName(path) == "iplrom.dat" ? _iplRomPath : _cgRomPath;
            return selected is not null ? File.Exists(selected) : _findRom(Path.GetFileName(path)) is { } file && File.Exists(file);
        }
    }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _profile.Id;
    public SerialSocket SerialSocket { get; } = new();
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];
    internal Func<GamepadButtons>? HostGamepad { get; set; }
    internal Func<int, GamepadButtons>? HostGamepadForPort { get; set; }
    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is not (1 or 2)) return false;
        GamepadButtons buttons = (up ? GamepadButtons.DPadUp : GamepadButtons.None)
            | (down ? GamepadButtons.DPadDown : GamepadButtons.None)
            | (left ? GamepadButtons.DPadLeft : GamepadButtons.None)
            | (right ? GamepadButtons.DPadRight : GamepadButtons.None)
            | (fire ? GamepadButtons.A : GamepadButtons.None);
        lock (_sync)
        {
            _remoteButtons[port - 1] = buttons;
            _machine.Bus.SetJoystick(port - 1, up, down, left, right, fire);
        }
        return true;
    }
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        string.Join("  ", registers.Where(register => register.Name is "PC" or "SR").Select(static register => $"{register.Name}={register.Value:X8}"));

    public bool SelectProfile(string profileId) => profileId.Equals(_profile.Id, StringComparison.OrdinalIgnoreCase);
    public bool SelectIplRom(string filePath) => SelectRom(filePath, X68000Profile.IplRomBytes, isIpl: true);
    public bool SelectCgRom(string filePath) => SelectRom(filePath, X68000Profile.CgRomBytes, isIpl: false);
    public void PowerCycle() { lock (_sync) { ResetSerialTransportUnsafe(); Rebuild(); } }
    public void Reset() { lock (_sync) { ResetSerialTransportUnsafe(); _machine.Reset(); _totalCycles = 0; BreakpointHit = false; _frameVersion++; } }
    public bool StepFrame()
    {
        lock (_sync)
        {
            ServeSerialUnsafe();
            if (!_hasIplRom) return false;
            BreakpointHit = false;
            if (HostGamepadForPort is { } perPort)
            {
                ApplyBusJoystick(0, _remoteButtons[0] | perPort(1));
                ApplyBusJoystick(1, _remoteButtons[1] | perPort(2));
            }
            else if (HostGamepad is not null)
            {
                ApplyBusJoystick(0, _remoteButtons[0] | HostGamepad());
            }
            if (_breakpoints.Count == 0) _totalCycles += _machine.AdvanceFrame();
            else
            {
                long target = _profile.CpuClockHz / FramesPerSecond;
                long cycles = 0;
                while (cycles < target)
                {
                    long step = _machine.Machine.RunInstruction();
                    if (step <= 0) break;
                    cycles += step;
                    if (_breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter)) { BreakpointHit = true; break; }
                }
                _totalCycles += cycles;
            }
            _frameVersion++;
            return BreakpointHit;
        }
    }

    private void ApplyBusJoystick(int portIndex, GamepadButtons buttons) => _machine.Bus.SetJoystick(
        portIndex,
        (buttons & GamepadButtons.DPadUp) != 0,
        (buttons & GamepadButtons.DPadDown) != 0,
        (buttons & GamepadButtons.DPadLeft) != 0,
        (buttons & GamepadButtons.DPadRight) != 0,
        (buttons & GamepadButtons.A) != 0);
    public void StepInstruction() { lock (_sync) { ServeSerialUnsafe(); if (!_hasIplRom) return; _totalCycles += _machine.Machine.RunInstruction(); _frameVersion++; } }
    public bool TypeText(string text) { lock (_sync) return _machine.Bus.TypeText(text); }
    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("X68000 frame must be 1024x1024.", nameof(bgra));
        lock (_sync) { if (lastVersion == _frameVersion) return false; _machine.CopyFrameTo(bgra); lastVersion = _frameVersion; return true; }
    }
    public int SampleRate => X68000Opm.SampleRate;
    public int ReadSamples(Span<short> destination)
    {
        lock (_sync) return _machine.Bus.ReadAudioSamples(destination);
    }
    public int ReadStereoSamples(Span<short> interleaved)
    {
        lock (_sync)
        {
            int frames = _machine.Bus.ReadStereoSamples(interleaved);
            if (frames > 0 && _wavRecorder.IsRecording) _wavRecorder.WriteSamples(interleaved[..(frames * 2)]);
            return frames;
        }
    }
    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, SampleRate, 2);
    public string? StopWavRecording() => _wavRecorder.Stop();
    public byte[] SaveState()
    { lock (_sync) return JsonSerializer.SerializeToUtf8Bytes(new X68000SaveState(1, _profile.Id, _iplRomSha256, _cgRomSha256, _totalCycles, _machine.Capture())); }
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes) throw new InvalidDataException("X68000 save state is too large.");
        X68000SaveState? state = JsonSerializer.Deserialize<X68000SaveState>(data);
        if (state is not { Version: 1, Machine: not null } || state.ProfileId != _profile.Id || state.TotalCycles < 0) throw new InvalidDataException("Not an X68000 save state.");
        lock (_sync)
        {
            X68000Machine machine = CreateMachine(out bool hasIpl, out bool hasCg, out bool invalidIpl, out bool invalidCg);
            if (!string.Equals(state.IplRomSha256, _iplRomSha256, StringComparison.Ordinal) || !string.Equals(state.CgRomSha256, _cgRomSha256, StringComparison.Ordinal))
                throw new InvalidDataException("X68000 save state requires the same local IPL and CGROM images used when it was saved.");
            machine.Restore(state.Machine);
            ResetSerialTransportUnsafe();
            _machine = machine; _hasIplRom = hasIpl; _hasCgRom = hasCg; _invalidIplRom = invalidIpl; _invalidCgRom = invalidCg;
            _totalCycles = state.TotalCycles; BreakpointHit = false; _frameVersion++;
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
    public byte[] ReadMemory(uint address, int length)
    { ArgumentOutOfRangeException.ThrowIfNegative(length); lock (_sync) { byte[] result = new byte[length]; for (int i = 0; i < length; i++) result[i] = _machine.Bus.ReadByte(address + (uint)i, M68kFunctionCode.SupervisorData); return result; } }
    public string DisassembleAt(uint address, int instructionCount)
    { lock (_sync) return Disassembler68000.Disassemble(address, instructionCount, a => _machine.Bus.ReadByte(a, M68kFunctionCode.SupervisorProgram), _machine.Machine.Cpu.ProgramCounter, _breakpoints); }
    public bool ToggleBreakpoint(uint address) { lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }

    internal X68000Machine Machine { get { lock (_sync) return _machine; } }
    public void Dispose() { MediaLocks.Unregister(this); ResetSerialTransportUnsafe(); _serialPort.Dispose(); _wavRecorder.Dispose(); }

    private void Rebuild() { _machine = CreateMachine(out _hasIplRom, out _hasCgRom, out _invalidIplRom, out _invalidCgRom); _totalCycles = 0; BreakpointHit = false; _frameVersion++; }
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
    private X68000Machine CreateMachine(out bool hasIpl, out bool hasCg, out bool invalidIpl, out bool invalidCg)
    {
        byte[] ipl = ReadRom("iplrom.dat", X68000Profile.IplRomBytes, _iplRomPath, out hasIpl, out invalidIpl, out _iplRomPath) ?? new byte[X68000Profile.IplRomBytes];
        byte[] cg = ReadRom("cgrom.dat", X68000Profile.CgRomBytes, _cgRomPath, out hasCg, out invalidCg, out _cgRomPath) ?? new byte[X68000Profile.CgRomBytes];
        _iplRomSha256 = hasIpl ? Convert.ToHexString(SHA256.HashData(ipl)) : string.Empty;
        _cgRomSha256 = hasCg ? Convert.ToHexString(SHA256.HashData(cg)) : string.Empty;
        X68000Machine machine = X68000Machine.Create(_profile, ipl, cg);
        for (int i = 0; i < _disks.Length; i++)
            if (_disks[i] is { } disk) machine.Bus.Storage.InsertDisk(i, disk);
        return machine;
    }
    private byte[]? ReadRom(string file, int expectedBytes, string? selectedPath, out bool found, out bool invalid, out string? pathUsed)
    {
        found = false; invalid = false; pathUsed = selectedPath;
        try
        {
            string? path = selectedPath ?? _findRom(file);
            if (path is null) return null;
            byte[] data = File.ReadAllBytes(path);
            if (data.Length != expectedBytes) { invalid = true; return null; }
            found = true; pathUsed = Path.GetFullPath(path); return data;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { invalid = true; }
        return null;
    }
    private bool SelectRom(string filePath, int expectedBytes, bool isIpl)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
            if (new FileInfo(fullPath).Length != expectedBytes) return false;
            _ = File.ReadAllBytes(fullPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }

        lock (_sync)
        {
            if (isIpl) _iplRomPath = fullPath; else _cgRomPath = fullPath;
            ResetSerialTransportUnsafe();
            Rebuild();
        }
        return isIpl ? _hasIplRom : _hasCgRom;
    }
    private static string? FindLocalRom(string file)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string path = Path.Combine(directory.FullName, "roms", "x68000", file);
            if (File.Exists(path)) return path;
            directory = directory.Parent;
        }
        return null;
    }
}
