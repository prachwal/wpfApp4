using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.Amiga;
using WpfApp4.Services;

namespace WpfApp4.Modules.Amiga.Services;

public sealed record AmigaSaveState(int Version, string ProfileId, long TotalCycles, AmigaMachineSnapshot Machine);

/// <summary>Scoped A500 session. Guest execution is disabled until a local Kickstart ROM is found.</summary>
public sealed class AmigaEmulatorSession : IRasterMachineSession
{
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private readonly Lock _sync = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly Func<string?> _findRom;
    private AmigaProfile _profile = AmigaProfile.All[0];
    private AmigaMachine _machine;
    private byte[] _rom;
    private bool _hasRom;
    private long _frameVersion;

    public AmigaEmulatorSession(ILocalizationService localization) : this(localization, FindLocalRom) { }
    internal AmigaEmulatorSession(ILocalizationService localization, Func<string?> findRom)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _findRom = findRom ?? throw new ArgumentNullException(nameof(findRom));
        _rom = LoadRom(out _hasRom); _machine = AmigaMachine.Create(_profile, _rom);
        Profiles = [.. AmigaProfile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
    }
    public int FrameWidth => AmigaProfile.Width;
    public int FrameHeight => AmigaProfile.Height;
    public int FramesPerSecond => 50;
    public int ClockHz => _profile.CpuClockHz;
    public string CpuArchitecture => "Motorola 68000 + OCS custom chips";
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public bool HasRom => _hasRom;
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _profile.Id;
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        string.Join("  ", registers.Where(register => register.Name is "PC" or "SR").Select(static register => $"{register.Name}={register.Value:X8}"));

    public bool SelectProfile(string profileId)
    {
        AmigaProfile? profile = AmigaProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return false;
        lock (_sync) { _profile = profile; Rebuild(); }
        return true;
    }
    public void PowerCycle() { lock (_sync) Rebuild(); }
    public void Reset() { lock (_sync) { _machine.Reset(); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }
    public bool StepFrame()
    {
        lock (_sync)
        {
            if (!_hasRom) return false;
            BreakpointHit = false; long cycles = 0;
            while (cycles < AmigaProfile.FrameCycles)
            {
                long step = _breakpoints.Count == 0 ? _machine.Machine.Run(AmigaProfile.FrameCycles - cycles, CancellationToken.None).CyclesExecuted : _machine.Machine.RunInstruction();
                if (step <= 0) break;
                cycles += step; BreakpointHit = _breakpoints.Contains((ushort)_machine.Machine.Cpu.ProgramCounter);
                if (BreakpointHit) break;
            }
            TotalCycles += cycles; _frameVersion++; return BreakpointHit;
        }
    }
    public void StepInstruction() { lock (_sync) { if (!_hasRom) return; TotalCycles += _machine.Machine.RunInstruction(); _frameVersion++; } }
    /// <summary>Presses and releases the keys for a text; refused whole when a character has no key or it does not fit.</summary>
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            AmigaKeyboard keyboard = _machine.Bus.Keyboard;
            int codes = 0;
            foreach (char character in text)
            {
                if (!AmigaKeyMap.TryGetCharacter(character, out _, out bool shift)) return false;
                codes += shift ? 4 : 2;
            }

            if (!_hasRom || codes > AmigaKeyboard.Capacity - keyboard.Waiting) return false;
            foreach (char character in text)
            {
                _ = AmigaKeyMap.TryGetCharacter(character, out byte code, out bool shift);
                if (shift) keyboard.SetKey(AmigaKeyMap.LeftShift, true);
                keyboard.SetKey(code, true);
                keyboard.SetKey(code, false);
                if (shift) keyboard.SetKey(AmigaKeyMap.LeftShift, false);
            }

            return true;
        }
    }
    public void SetKey(byte code, bool down) { lock (_sync) _machine.Bus.Keyboard.SetKey(code, down); }
    public void ReleaseKeys() { lock (_sync) _machine.Bus.Keyboard.ReleaseAll(); }
    public bool SetMouse(int deltaX, int deltaY, bool leftButton, bool rightButton = false)
    {
        lock (_sync)
        {
            _machine.Bus.Custom.MoveMouse(deltaX, deltaY);
            _machine.Bus.SetMouseButtons(leftButton, rightButton);
            return _hasRom;
        }
    }
    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("Amiga frame must be 640x256.", nameof(bgra));
        lock (_sync) { if (lastVersion == _frameVersion) return false; _machine.CopyFrameTo(bgra); lastVersion = _frameVersion; return true; }
    }
    public byte[] SaveState()
    { lock (_sync) return JsonSerializer.SerializeToUtf8Bytes(new AmigaSaveState(1, _profile.Id, TotalCycles, _machine.Capture())); }
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes) throw new InvalidDataException("Amiga save state is too large.");
        AmigaSaveState? state = JsonSerializer.Deserialize<AmigaSaveState>(data);
        AmigaProfile? profile = state is null ? null : AmigaProfile.All.FirstOrDefault(item => item.Id == state.ProfileId);
        if (state is not { Version: 1, Machine: not null } || profile is null || state.TotalCycles < 0) throw new InvalidDataException("Not an Amiga save state.");
        byte[] rom = LoadRom(out bool hasRom); AmigaMachine machine = AmigaMachine.Create(profile, rom); machine.Restore(state.Machine);
        lock (_sync) { _profile = profile; _rom = rom; _hasRom = hasRom; _machine = machine; TotalCycles = state.TotalCycles; BreakpointHit = false; _frameVersion++; }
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
    public byte[] ReadMemory(ushort address, int length)
    { ArgumentOutOfRangeException.ThrowIfNegative(length); lock (_sync) { byte[] result = new byte[length]; for (int i=0;i<length;i++) result[i]=_machine.Bus.ReadByte((uint)(address+i), M68kFunctionCode.SupervisorData); return result; } }
    public string DisassembleAt(ushort address, int instructionCount)
    { lock (_sync) return Disassembler68000.Disassemble(address, instructionCount, a => _machine.Bus.ReadByte(a, M68kFunctionCode.SupervisorProgram), (ushort)_machine.Machine.Cpu.ProgramCounter, _breakpoints.Select(static item => (uint)item).ToHashSet()); }
    public bool ToggleBreakpoint(ushort address) { lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<ushort> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }

    private void Rebuild() { _rom = LoadRom(out _hasRom); _machine = AmigaMachine.Create(_profile, _rom); TotalCycles=0; BreakpointHit=false; _frameVersion++; }
    private byte[] LoadRom(out bool available)
    {
        available = false;
        try
        {
            string? path = _findRom();
            if (path is not null && new FileInfo(path).Length is 262144 or 524288)
            { byte[] image = File.ReadAllBytes(path); available=true; return image; }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new byte[256 * 1024];
    }
    private static string? FindLocalRom()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            foreach (string file in new[] { "kick13.rom", "kick204.rom" })
            { string path = Path.Combine(directory.FullName, "roms", "amiga", file); if (File.Exists(path)) return path; }
            directory = directory.Parent;
        }
        return null;
    }
}
