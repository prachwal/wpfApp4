using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Terminal;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Cpm;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Cpm.Services;

/// <summary>Contents of a <c>.cpmstate</c> file. The files on drive A: are not part of it.</summary>
public sealed record CpmSaveState(
    int Version, string ProfileId, long TotalCycles, CpuSnapshot Cpu, byte[] Ram,
    byte[] Screen, int CursorColumn, int CursorRow, byte[] PendingInput,
    CpmBdosState Bdos, CpmCommandState Command, int? ClockHz = null);

/// <summary>
/// Thread-safe host of the CP/M computer: 60 Hz stepping, the key queue, the 80x25 terminal, drive A: as a host
/// folder, .COM loading, debugger access and save states.
/// </summary>
public sealed partial class CpmEmulatorSession : IRasterMachineSession, IDisposable, IMediaHolder
{
    public const int FramesPerSecond = 60;
    public const int MaxPendingInput = 4096;
    private const int SliceCycles = 1024;
    private const int SaveStateVersion = 2;
    private const long MaxStateFileBytes = 1024 * 1024;
    private const int MemoryLength = 0x10000;
    private const uint Background = 0xFF101418;
    private const uint Foreground = 0xFFD8DEE4;

    private readonly Lock _sync = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly Queue<byte> _pendingInput = new();
    private TextScreen _screen = new();
    private CpmMachine _machine;
    private long _version;

    public CpmEmulatorSession()
        : this(DriveDirectoryFor(1))
    {
    }

    /// <summary>
    /// The application's drive folder of a copy of the machine, so that copies do not change each other's files: the
    /// first one keeps "CpmDrive", where the files already are, the others get "CpmDrive-2" and so on.
    /// </summary>
    public static string DriveDirectoryFor(int copy, string? configuredDirectory = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(copy, 1);
        if (!string.IsNullOrWhiteSpace(configuredDirectory))
        {
            string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(configuredDirectory));
            return copy == 1 ? directory : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{directory}-{copy}");
        }
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4",
            copy == 1 ? "CpmDrive" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"CpmDrive-{copy}"));
    }

    /// <param name="defaultDriveDirectory">The application's own drive folder, used until another one is mounted.</param>
    public CpmEmulatorSession(string defaultDriveDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultDriveDirectory);
        _printerHost = new PrinterHost(PrinterTransport.Centronics, SetPrinterCapture);
        _printerHost.Changed += OnPrinterHostChanged;
        DefaultDriveDirectory = Path.GetFullPath(defaultDriveDirectory);
        DriveDirectory = DefaultDriveDirectory;
        SelectedProfile = CpmProfile.All[0];
        _machine = CreateMachine(SelectedProfile, _screen);
        lock (MediaLocks.Sync)
        {
            if (MediaLocks.IsTaken(this, DriveSlot, DriveDirectory, writable: true))
            {
                SetDriveUnsafe(DriveDirectory, writable: false);
            }

            MediaLocks.Register(this);
        }
    }

    private const string DriveSlot = "drive-a";

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync)
            {
                return [new MediaUse(DriveSlot, DriveDirectory, IsDriveWritable)];
            }
        }
    }

    public void Dispose()
    {
        _printerHost.Changed -= OnPrinterHostChanged;
        _printerHost.Dispose();
        MediaLocks.Unregister(this);
    }

    public string DefaultDriveDirectory { get; }

    public string DriveDirectory { get; private set; }

    /// <summary>Whether programs may create, change and delete files in <see cref="DriveDirectory"/>.</summary>
    public bool IsDriveWritable { get; private set; } = true;

    public CpmProfile SelectedProfile { get; private set; }

    public MachineConfiguration Configuration { get; private set; } = CpmConfigurations.For(CpmProfile.All[0]);

    public MachineConfiguration ActiveConfiguration { get; private set; } = CpmConfigurations.For(CpmProfile.All[0]);

    public bool SetConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (CpmConfigurations.Resolve(configuration) is null) return false;
        lock (_sync) Configuration = configuration;
        return true;
    }

    public int FrameWidth => TextScreen.Columns * BuiltInRetroFont.Instance.GlyphWidth;

    public int FrameHeight => TextScreen.Rows * BuiltInRetroFont.Instance.GlyphHeight;

    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;

    public int ClockHz => SelectedProfile.ClockHz;

    public string CpuArchitecture => SelectedProfile.Cpu switch
    {
        CpmCpu.Z80 => "Zilog Z80",
        CpmCpu.I8085 => "Intel 8085",
        _ => "Intel 8080",
    };

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    public string SelectedProfileId => SelectedProfile.Id;

    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
        [.. CpmProfile.All.Select(p => new EmulatorProfileInfo(p.Id, p.DisplayName))];

    /// <summary>True after HLT: nothing can wake the processor, only a reset.</summary>
    public bool IsHalted
    {
        get
        {
            lock (_sync)
            {
                return _machine.Machine.Cpu.Halted;
            }
        }
    }

    public bool SelectProfile(string profileId)
    {
        if (CpmProfile.FindById(profileId) is not { } profile)
        {
            return false;
        }

        lock (_sync)
        {
            Configuration = CpmConfigurations.For(profile);
            ActiveConfiguration = Configuration;
            ReplaceUnsafe(profile);
        }

        return true;
    }

    public void PowerCycle()
    {
        lock (_sync)
        {
            if (CpmConfigurations.Resolve(Configuration) is { } profile)
            {
                ActiveConfiguration = Configuration;
                ReplaceUnsafe(profile);
            }
        }
    }

    // Without a BIOS in memory there is no warm reset to keep: reset loads the system again.
    public void Reset() => PowerCycle();

    /// <summary>
    /// Makes an existing folder drive A:. It starts write protected, so that a program cannot damage the user's
    /// files unless the user allows it.
    /// </summary>
    public bool MountDrive(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            MediaLocks.Claim(this, DriveSlot, directory, writable: false);
            SetDriveUnsafe(Path.GetFullPath(directory), writable: false);
        }

        return true;
    }

    /// <summary>Back to the machine's own folder; write protected while another machine has it.</summary>
    public void UseDefaultDrive()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            SetDriveUnsafe(DefaultDriveDirectory, !MediaLocks.IsTaken(this, DriveSlot, DefaultDriveDirectory, writable: true));
        }
    }

    /// <exception cref="MediaInUseException">Allowing writes to a folder another machine has.</exception>
    public void SetDriveWritable(bool writable)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (writable)
            {
                MediaLocks.Claim(this, DriveSlot, DriveDirectory, writable: true);
            }

            SetDriveUnsafe(DriveDirectory, writable);
        }
    }

    /// <summary>Loads a .COM image at $0100 and runs it.</summary>
    /// <exception cref="ArgumentException">The image does not fit.</exception>
    public void StartProgram(byte[] program)
    {
        ArgumentNullException.ThrowIfNull(program);
        lock (_sync)
        {
            _machine.StartProgram(program);
            _pendingInput.Clear();
            _version++;
        }
    }

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            long budget = ClockHz / FramesPerSecond;
            long executed = 0;
            while (executed < budget && !BreakpointHit)
            {
                long cycles = _breakpoints.Count > 0
                    ? _machine.Machine.RunInstruction()
                    : _machine.Machine.Run(Math.Min(SliceCycles, budget - executed), CancellationToken.None).CyclesExecuted;
                if (cycles <= 0)
                {
                    break;
                }

                executed += cycles;
                BreakpointHit = _breakpoints.Contains((ushort)_machine.Machine.Cpu.ProgramCounter);
            }

            TotalCycles += executed;
            _version++;
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            TotalCycles += _machine.Machine.RunInstruction();
            _version++;
        }
    }

    /// <summary>
    /// Queues printable ASCII, Return, backspace, tab, Ctrl+P, Escape and Ctrl+C. A text that does not fit in the buffer is
    /// refused as a whole.
    /// </summary>
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] keys = [.. text
            .Replace("\r\n", "\r", StringComparison.Ordinal)
            .Replace('\n', '\r')
            .Where(c => c is >= ' ' and <= '~' or '\r' or '\b' or '\t' or '\u0010' or '\u001B' or '\u0003')
            .Select(c => (byte)c)];
        lock (_sync)
        {
            if (keys.Length == 0 || _pendingInput.Count + keys.Length > MaxPendingInput)
            {
                return false;
            }

            foreach (byte key in keys)
            {
                _pendingInput.Enqueue(key);
            }

            return true;
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            return _screen.ReadText();
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        lock (_sync)
        {
            if (lastVersion == _version)
            {
                return false;
            }

            lastVersion = _version;
            TextCellRenderer.Render(
                BuiltInRetroFont.Instance, _screen.Cells, TextScreen.Columns, bgra, Foreground, Background,
                (_screen.CursorRow * TextScreen.Columns) + _screen.CursorColumn);
            return true;
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            return Z80Registers.Read(cpu.GetRegister, SelectedProfile.Cpu == CpmCpu.Z80);
        }
    }

    /// <summary>Both the 8080 and the Z80 core take register writes.</summary>
    public bool CanWriteRegisters => true;

    /// <summary>
    /// Writes a register the processor knows: A, F, B, C, D, E, H, L, SP, PC and, on the Z80, its index, shadow,
    /// interrupt and refresh registers.
    /// </summary>
    /// <exception cref="ArgumentException">The processor has no such register.</exception>
    public void SetRegister(string name, long value)
    {
        lock (_sync)
        {
            ((IDebuggableCpu)_machine.Machine.Cpu).SetRegister(name, value);
        }
    }

    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) => Z80Registers.Format(registers);

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = _machine.Machine.Bus.Read(unchecked((ushort)(address + i)));
            }

            return data;
        }
    }

    /// <summary>8080 code is shown with Zilog mnemonics; its opcodes are a subset of the Z80 ones.</summary>
    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync)
        {
            return DisassemblerZ80.Disassemble(a => _machine.Machine.Bus.Read(a), (ushort)address, instructionCount);
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            if (_breakpoints.Add((ushort)address))
            {
                return true;
            }

            _ = _breakpoints.Remove((ushort)address);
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
            return [.. _breakpoints.Order().Select(static address => (uint)address)];
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            return JsonSerializer.SerializeToUtf8Bytes(new CpmSaveState(
                SaveStateVersion, SelectedProfile.Id, TotalCycles, _machine.Machine.Cpu.Capture(),
                ReadMemory(0, MemoryLength), _screen.Cells.ToArray(), _screen.CursorColumn, _screen.CursorRow,
                [.. _pendingInput], _machine.Bdos.CaptureState(), _machine.CaptureCommandState(), (int)SelectedProfile.ClockHz));
        }
    }

    /// <summary>Restores a state. The running machine is replaced only after the whole file was accepted.</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateFileBytes)
        {
            throw new InvalidDataException("The save state file is too large.");
        }

        try
        {
            CpmSaveState? state = JsonSerializer.Deserialize<CpmSaveState>(data);
            if (state is not { Version: 1 or SaveStateVersion, Cpu: not null, Screen: not null, Bdos: not null, Command: not null }
                || state.Ram is not { Length: MemoryLength }
                || state.PendingInput is not { Length: <= MaxPendingInput }
                || state.TotalCycles < 0
                || CpmProfile.FindById(state.ProfileId) is not { } profile)
            {
                throw new InvalidDataException("Not a CP/M save state.");
            }

            lock (_sync)
            {
                MachineConfiguration configuration = CpmConfigurations.For(profile).WithNumberParameter(MachineConfiguration.ClockParameter, state.ClockHz ?? profile.ClockHz);
                profile = CpmConfigurations.Resolve(configuration) ?? throw new InvalidDataException("Invalid CP/M clock.");
                TextScreen screen = new();
                CpmMachine machine = CreateMachine(profile, screen);
                for (int i = 0; i < MemoryLength; i++)
                {
                    machine.Machine.Bus.Write((uint)i, state.Ram[i]);
                }

                screen.Restore(state.Screen, state.CursorColumn, state.CursorRow);
                machine.Bdos.RestoreState(state.Bdos);
                machine.RestoreCommandState(state.Command);
                machine.Machine.Cpu.Restore(state.Cpu);

                _machine = machine;
                _screen = screen;
                SelectedProfile = profile;
                Configuration = configuration;
                ActiveConfiguration = configuration;
                _pendingInput.Clear();
                foreach (byte value in state.PendingInput)
                {
                    _pendingInput.Enqueue(value);
                }

                TotalCycles = state.TotalCycles;
                BreakpointHit = false;
                _version++;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Not a CP/M save state.", ex);
        }
    }

    // The queue is read by the BDOS while the machine runs, which only happens under the lock.
    private CpmMachine CreateMachine(CpmProfile profile, TextScreen screen)
    {
        CpmMachine machine = CpmMachine.Create(
            profile, screen.Write, () => _pendingInput.TryDequeue(out byte key) ? key : null, DriveDirectory,
            value => _printerCapture?.Add(value));
        machine.Bdos.HostWriteProtected = !IsDriveWritable;
        return machine;
    }

    private void ReplaceUnsafe(CpmProfile profile)
    {
        TextScreen screen = new();
        _pendingInput.Clear();
        _machine = CreateMachine(profile, screen);
        _screen = screen;
        SelectedProfile = profile;
        TotalCycles = 0;
        BreakpointHit = false;
        _version++;
    }

    private void SetDriveUnsafe(string directory, bool writable)
    {
        DriveDirectory = directory;
        IsDriveWritable = writable;
        _machine.Bdos.DriveDirectory = directory;
        _machine.Bdos.HostWriteProtected = !writable;
    }
}
