using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Terminal;
using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Machines.Console6502;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Console6502.Services;

/// <summary>Contents of a <c>.c65state</c> file.</summary>
public sealed record Console6502SaveState(
    int Version, string ProfileId, long TotalCycles, CpuSnapshot Cpu, byte[] Ram,
    byte[] Screen, int CursorColumn, int CursorRow, byte[] PendingInput);

/// <summary>
/// Thread-safe host of the Console 6502: 60 Hz stepping, input queue, text screen rendering with the built-in
/// retro font, debugger access, raw program loading and save states.
/// </summary>
public sealed class Console6502EmulatorSession : IRasterMachineSession, IMachineDebugSession
{
    public const int FrameWidth = TextScreen.Columns * 8;
    public const int FrameHeight = TextScreen.Rows * 16;
    public const int FramesPerSecond = 60;
    public const int MaxPendingInput = 4096;
    private const int SaveStateVersion = 1;
    private const int InputSliceCycles = 256;
    private const long MaxStateFileBytes = 1024 * 1024;
    private const uint Background = 0xFF101418;
    private const uint Foreground = 0xFFD8DEE4;

    private readonly Lock _sync = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly Queue<byte> _pendingInput = new();
    private TextScreen _screen = new();
    private Console6502Machine _machine;
    private byte? _byteInPort;
    private long _version;

    public Console6502EmulatorSession()
    {
        SelectedProfile = Console6502Profile.All[0];
        _machine = CreateMachine(SelectedProfile, _screen);
    }

    public Console6502Profile SelectedProfile { get; private set; }

    int IRasterMachineSession.FrameWidth => FrameWidth;

    int IRasterMachineSession.FrameHeight => FrameHeight;

    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;

    public int ClockHz => SelectedProfile.ClockHz;

    public string SelectedProfileId => SelectedProfile.Id;

    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
        [.. Console6502Profile.All.Select(p => new EmulatorProfileInfo(p.Id, p.DisplayName))];

    public bool SelectProfile(string profileId)
    {
        if (Console6502Profile.FindById(profileId) is not { } profile)
        {
            return false;
        }

        Reconfigure(profile);
        return true;
    }

    public void PowerCycle() => Reconfigure(SelectedProfile);

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    /// <summary>Power cycle: a new machine with cleared RAM and screen. Breakpoints are kept.</summary>
    public void Reconfigure(Console6502Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        lock (_sync)
        {
            TextScreen screen = new();
            _machine = CreateMachine(profile, screen);
            _screen = screen;
            SelectedProfile = profile;
            _pendingInput.Clear();
            _byteInPort = null;
            TotalCycles = 0;
            BreakpointHit = false;
            _version++;
        }
    }

    // This teaching machine has no state worth keeping over a reset: it is a power cycle.
    public void Reset() => PowerCycle();

    /// <summary>Runs one 1/60 s frame. Returns true when it stopped on a breakpoint.</summary>
    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            long budget = SelectedProfile.ClockHz / FramesPerSecond;
            long executed = 0;
            while (executed < budget && !BreakpointHit)
            {
                FeedInputUnsafe();
                long cycles = _breakpoints.Count > 0
                    ? _machine.Machine.RunInstruction()
                    : _machine.Machine.Run(Math.Min(InputSliceCycles, budget - executed), CancellationToken.None).CyclesExecuted;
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
            FeedInputUnsafe();
            TotalCycles += _machine.Machine.RunInstruction();
            _version++;
        }
    }

    /// <summary>Queues printable ASCII, CR and backspace; LF becomes CR. Returns false if nothing was accepted.</summary>
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            bool accepted = false;
            foreach (char raw in text.Replace("\r\n", "\r", StringComparison.Ordinal))
            {
                char c = raw == '\n' ? '\r' : raw;
                if ((c is >= ' ' and <= '~' or '\r' or '\b') && _pendingInput.Count < MaxPendingInput)
                {
                    _pendingInput.Enqueue((byte)c);
                    accepted = true;
                }
            }

            return accepted;
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            return _screen.ReadText();
        }
    }

    /// <summary>Draws the screen when it changed since <paramref name="lastVersion"/>.</summary>
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight)
        {
            throw new ArgumentException("The buffer must hold one 640x400 frame.", nameof(bgra));
        }

        lock (_sync)
        {
            if (lastVersion == _version)
            {
                return false;
            }

            lastVersion = _version;
            RenderUnsafe(bgra);
            return true;
        }
    }

    public void LoadProgram(byte[] program, ushort loadAddress, ushort? startAddress)
    {
        ArgumentNullException.ThrowIfNull(program);
        lock (_sync)
        {
            _machine.LoadProgram(loadAddress, program, startAddress);
            _version++;
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            return
            [
                new("PC", (uint)cpu.GetRegister("PC"), 16),
                new("A", (uint)cpu.GetRegister("A"), 8),
                new("X", (uint)cpu.GetRegister("X"), 8),
                new("Y", (uint)cpu.GetRegister("Y"), 8),
                new("SP", (uint)cpu.GetRegister("SP"), 8),
                new("P", (uint)cpu.GetRegister("P"), 8),
            ];
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = _machine.Peek(unchecked((ushort)(address + i)));
            }

            return data;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync)
        {
            return Disassembler6502.Disassemble(
                (ushort)address, instructionCount, _machine.Peek, (ushort)_machine.Machine.Cpu.ProgramCounter, _breakpoints);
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

    public CpuMonitorDefinition? MonitorDefinition => Mos6502Monitor.Instance;

    public bool CanWriteMemory => true;

    public void WriteMemory(uint address, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        lock (_sync)
        {
            for (int index = 0; index < data.Length; index++)
            {
                uint target = address + (uint)index;
                if (target < Console6502Machine.RamLength)
                {
                    _machine.Machine.Bus.Write(target, data[index]);
                }
            }

            _version++;
        }
    }

    public bool CanWriteRegisters => true;

    public void SetRegister(string name, long value)
    {
        lock (_sync)
        {
            ((IDebuggableCpu)_machine.Machine.Cpu).SetRegister(name, value);
            _version++;
        }
    }

    public bool CanRunTo => true;

    public bool RunTo(uint address)
    {
        lock (_sync)
        {
            ushort target = (ushort)address;
            BreakpointHit = false;
            long executed = 0;
            // One instruction per step; bounded so a program that never reaches the target cannot hang the UI.
            for (int guard = 0; guard < 2_000_000 && _machine.Machine.Cpu.ProgramCounter != target; guard++)
            {
                FeedInputUnsafe();
                executed += _machine.Machine.RunInstruction();
            }

            TotalCycles += executed;
            _version++;
            return _machine.Machine.Cpu.ProgramCounter == target;
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            byte[] ram = new byte[Console6502Machine.RamLength];
            for (int i = 0; i < ram.Length; i++)
            {
                ram[i] = _machine.Peek((ushort)i);
            }

            // A byte already handed to the console but not read by the program goes back to the head of the queue.
            byte[] pending = _byteInPort is { } waiting && _machine.Console.HasInput
                ? [waiting, .. _pendingInput]
                : [.. _pendingInput];

            return JsonSerializer.SerializeToUtf8Bytes(new Console6502SaveState(
                SaveStateVersion, SelectedProfile.Id, TotalCycles, _machine.Machine.Cpu.Capture(), ram,
                _screen.Cells.ToArray(), _screen.CursorColumn, _screen.CursorRow, pending));
        }
    }

    /// <summary>Restores a state. The running machine is replaced only after the whole file was accepted.</summary>
    /// <exception cref="InvalidDataException">The file is not a usable Console 6502 state.</exception>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateFileBytes)
        {
            throw new InvalidDataException("The save state file is too large.");
        }

        try
        {
            Console6502SaveState? state = JsonSerializer.Deserialize<Console6502SaveState>(data);
            if (state is not { Version: SaveStateVersion, Cpu: not null, Screen: not null }
                || Console6502Profile.FindById(state.ProfileId) is not { } profile
                || state.Ram is not { Length: Console6502Machine.RamLength }
                || state.PendingInput is not { Length: <= MaxPendingInput + 1 }
                || state.TotalCycles < 0)
            {
                throw new InvalidDataException("Not a Console 6502 save state.");
            }

            TextScreen screen = new();
            Console6502Machine machine = CreateMachine(profile, screen);
            for (int i = 0; i < state.Ram.Length; i++)
            {
                machine.Machine.Bus.Write((uint)i, state.Ram[i]);
            }

            screen.Restore(state.Screen, state.CursorColumn, state.CursorRow);
            machine.Machine.Cpu.Restore(state.Cpu);

            lock (_sync)
            {
                _machine = machine;
                _screen = screen;
                SelectedProfile = profile;
                _pendingInput.Clear();
                foreach (byte value in state.PendingInput)
                {
                    _pendingInput.Enqueue(value);
                }

                _byteInPort = null;
                TotalCycles = state.TotalCycles;
                BreakpointHit = false;
                _version++;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Not a Console 6502 save state.", ex);
        }
    }

    private static Console6502Machine CreateMachine(Console6502Profile profile, TextScreen screen)
    {
        var configuration = Console6502Configurations.For(profile);
        Console6502Machine machine = Console6502Machine.Create((int)configuration.NumberParameter(MachineConfiguration.ClockParameter)!.Value);
        machine.Console.OutputByte += screen.Write;
        return machine;
    }

    // One byte at a time, so that at most one unread byte lives outside the host queue.
    private void FeedInputUnsafe()
    {
        if (!_machine.Console.HasInput && _pendingInput.TryPeek(out byte value) && _machine.Console.TryEnqueueInput(value))
        {
            _ = _pendingInput.Dequeue();
            _byteInPort = value;
        }
    }

    private void RenderUnsafe(Span<uint> bgra) => TextCellRenderer.Render(
        BuiltInRetroFont.Instance, _screen.Cells, TextScreen.Columns, bgra, Foreground, Background,
        (_screen.CursorRow * TextScreen.Columns) + _screen.CursorColumn);
}
