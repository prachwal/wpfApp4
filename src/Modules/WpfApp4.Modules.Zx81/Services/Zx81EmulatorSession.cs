using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Machines.Zx81;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Zx81.Services;

/// <summary>
/// Thread-safe host wrapper around <see cref="Zx81Machine"/>'s built machine: lazy ROM discovery,
/// frame stepping across the NMI/R-wrap-driven video loop, BGRA frame publishing, 8×5 keyboard
/// matrix, save states. Without a ROM the machine shows a clear "missing ROM" state instead of
/// crashing.
/// </summary>
public sealed class Zx81EmulatorSession : IRasterMachineSession
{
    private const int MaxStateBytes = 4 * 1024 * 1024;
    public const string ProfileId = "zx81";
    public const string RomFolder = "zx81";
    public const string RomFileName = "zx81.rom";
    public const int RomSize = Zx81Bus.RomSize;

    private static readonly JsonSerializerOptions StateOptions = new() { IncludeFields = true };

    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly ILocalizationService _localization;
    private BuiltMachine? _built;
    private Zx81Bus? _bus;
    private CpuZ80? _cpu;
    private long _totalCycles;

    public Zx81EmulatorSession(ILocalizationService localization)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        Profiles = [new EmulatorProfileInfo(ProfileId, localization.GetString("Nav_Zx81"))];
        UpdateRomProbeStatus();
    }

    public int FrameWidth => Zx81Display.Width;

    public int FrameHeight => Zx81Display.Height;

    public int FramesPerSecond => Zx81Machine.FrameRate;

    public int ClockHz => Zx81Machine.ClockHz;

    public string CpuArchitecture => "Zilog Z80";

    public long TotalCycles
    {
        get { lock (_sync) return _totalCycles; }
    }

    public bool BreakpointHit { get; private set; }

    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }

    public string SelectedProfileId => ProfileId;

    public bool HasValidRoms { get; private set; }

    public string RomSourceDescription { get; private set; } = "Missing ROM";

    public bool IsInitialized
    {
        get { lock (_sync) return _built is not null; }
    }

    public bool EnsureInitialized()
    {
        lock (_sync)
        {
            return EnsureInitializedUnsafe();
        }
    }

    public bool SelectProfile(string profileId) => profileId.Equals(ProfileId, StringComparison.OrdinalIgnoreCase);

    public void PowerCycle()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _built!.Machine.Reset();
            _totalCycles = 0;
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
            _totalCycles = 0;
        }
    }

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (_breakpoints.Count == 0)
            {
                _ = _built!.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None);
                _totalCycles = _built.Machine.TotalCpuCycles;
                return false;
            }

            long frameCycles = 0;
            long frameBudget = Zx81Machine.FrameCycles;
            while (frameCycles < frameBudget)
            {
                RunResult stepResult = _built!.Machine.Run(1, CancellationToken.None);
                if (stepResult.CyclesExecuted <= 0)
                {
                    break;
                }

                frameCycles += stepResult.CyclesExecuted;
                if (_breakpoints.Contains(_cpu!.ProgramCounter))
                {
                    BreakpointHit = true;
                    break;
                }
            }

            _totalCycles = _built!.Machine.TotalCpuCycles;
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _ = _built!.Machine.RunInstruction();
            _totalCycles = _built.Machine.TotalCpuCycles;
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight)
        {
            throw new ArgumentException("ZX81 framebuffer must be 256x192.", nameof(bgra));
        }

        lock (_sync)
        {
            if (_bus is null)
            {
                return false;
            }

            long version = _bus.Display.Version;
            if (lastVersion == version)
            {
                return false;
            }

            _ = _bus.Display.CopyFrameTo(bgra);
            lastVersion = version;
            return true;
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                throw new InvalidOperationException("The ZX81 machine cannot be built without its ROM.");
            }

            return JsonSerializer.SerializeToUtf8Bytes(_bus!.CaptureState(_totalCycles), StateOptions);
        }
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes)
        {
            throw new InvalidDataException("ZX81 save state is too large.");
        }

        Zx81MachineState? state;
        try
        {
            state = JsonSerializer.Deserialize<Zx81MachineState>(data, StateOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Not a ZX81 save state.", ex);
        }

        if (state is null || !state.IsValid)
        {
            throw new InvalidDataException("Not a ZX81 save state.");
        }

        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                throw new InvalidDataException("The ZX81 machine cannot be built without its ROM.");
            }

            _bus!.RestoreState(state);
            _totalCycles = state.TotalCycles;
            BreakpointHit = false;
        }
    }

    public bool TypeText(string text) => false;

    public string ReadScreenText() => string.Empty;

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            if (_cpu is null)
            {
                return [];
            }

            return
            [
                new("AF", unchecked((uint)_cpu.GetRegister("AF")), 16),
                new("BC", unchecked((uint)_cpu.GetRegister("BC")), 16),
                new("DE", unchecked((uint)_cpu.GetRegister("DE")), 16),
                new("HL", unchecked((uint)_cpu.GetRegister("HL")), 16),
                new("AF'", unchecked((uint)_cpu.GetRegister("AF'")), 16),
                new("BC'", unchecked((uint)_cpu.GetRegister("BC'")), 16),
                new("DE'", unchecked((uint)_cpu.GetRegister("DE'")), 16),
                new("HL'", unchecked((uint)_cpu.GetRegister("HL'")), 16),
                new("IX", unchecked((uint)_cpu.GetRegister("IX")), 16),
                new("IY", unchecked((uint)_cpu.GetRegister("IY")), 16),
                new("SP", unchecked((uint)_cpu.GetRegister("SP")), 16),
                new("PC", unchecked((uint)_cpu.GetRegister("PC")), 16),
                new("I", unchecked((uint)_cpu.GetRegister("I")), 8),
                new("R", unchecked((uint)_cpu.GetRegister("R")), 8),
                new("IFF1", unchecked((uint)_cpu.GetRegister("IFF1")), 1),
                new("IFF2", unchecked((uint)_cpu.GetRegister("IFF2")), 1),
                new("IM", unchecked((uint)_cpu.GetRegister("IM")), 2)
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
            byte[] buffer = new byte[length];
            if (_bus is null)
            {
                return buffer;
            }

            for (int i = 0; i < length; i++)
            {
                buffer[i] = _bus.Read((address + (uint)i) & 0xFFFF);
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
            if (_bus is null)
            {
                return string.Empty;
            }

            Zx81Bus bus = _bus;
            return DisassemblerZ80.Disassemble(addr => bus.Read(addr & 0xFFFFu), (ushort)address, instructionCount);
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            if (_breakpoints.Add(address))
            {
                return true;
            }

            _ = _breakpoints.Remove(address);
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

    /// <summary>Presses or releases a key in the 8×5 matrix; rows 0-7, columns 0-4.</summary>
    public void SetKey(int row, int column, bool pressed)
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _bus!.Keyboard.SetKey(row, column, pressed);
        }
    }

    private bool EnsureInitializedUnsafe()
    {
        if (_built is not null)
        {
            return true;
        }

        byte[]? romBytes = TryReadRom();
        if (romBytes is null)
        {
            HasValidRoms = false;
            RomSourceDescription = "Missing ROM";
            return false;
        }

        _built = Zx81Machine.Create(romBytes);
        _bus = (Zx81Bus)_built.Machine.Bus;
        _cpu = _bus.Cpu;
        HasValidRoms = true;
        RomSourceDescription = RomFileName;
        _totalCycles = 0;
        return true;
    }

    private void UpdateRomProbeStatus()
    {
        string? romPath = FindRomFile(RomFolder, RomFileName);
        if (IsValidRomFile(romPath, RomSize))
        {
            HasValidRoms = true;
            RomSourceDescription = RomFileName;
            return;
        }

        HasValidRoms = false;
        RomSourceDescription = "Missing ROM";
    }

    /// <summary>Walks up from the app directory looking for <c>roms/&lt;subFolder&gt;/&lt;fileName&gt;</c>;
    /// the same search the ZX80 and ZX Spectrum sessions use.</summary>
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

    /// <summary>Test hook: replaces the ROM probe with an in-memory image (null = no ROM).</summary>
    internal void SetRomForTests(byte[]? rom)
    {
        lock (_sync)
        {
            _built = null;
            _bus = null;
            _cpu = null;
            _romForTests = rom;
            HasValidRoms = rom is not null;
            RomSourceDescription = rom is null ? "Missing ROM" : RomFileName;
        }
    }

    private byte[]? _romForTests;

    private byte[]? TryReadRom()
    {
        byte[]? rom = _romForTests;
        if (rom is not null)
        {
            return rom;
        }

        string? path = FindRomFile(RomFolder, RomFileName);
        if (!IsValidRomFile(path, RomSize))
        {
            return null;
        }

        try
        {
            byte[] data = File.ReadAllBytes(path!);
            return data.Length == RomSize ? data : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool IsValidRomFile(string? path, int expectedSize)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        return new FileInfo(path).Length == expectedSize;
    }
}
