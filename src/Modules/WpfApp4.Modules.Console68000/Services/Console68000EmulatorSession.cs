using WpfApp4.Emu.Abstractions.Terminal;
using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.Console68000;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Console68000.Services;

/// <summary>Contents of a <c>.c68state</c> file.</summary>
public sealed record Console68000SaveState(
    int Version, string ProfileId, long TotalCycles, Console68000MachineSnapshot Machine,
    byte[] Screen, int CursorColumn, int CursorRow, byte[] PendingInput);

/// <summary>
/// Thread-safe host of the Console 68000: 60 Hz stepping, input queue, text screen rendering with the built-in
/// retro font, debugger access, raw program loading and save states.
/// </summary>
public sealed class Console68000EmulatorSession : IRasterMachineSession
{
    public const int FrameWidth = TextScreen.Columns * 8;
    public const int FrameHeight = TextScreen.Rows * 16;
    public const int FramesPerSecond = 60;
    public const int MaxPendingInput = 4096;
    private const int SaveStateVersion = 1;
    private const int InputSliceCycles = 256;
    private const long MaxStateFileBytes = 2 * 1024 * 1024;
    private const uint Background = 0xFF101418;
    private const uint Foreground = 0xFFD8DEE4;

    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly Queue<byte> _pendingInput = new();
    private TextScreen _screen = new();
    private Console68000Machine _machine;
    private long _version;

    public Console68000EmulatorSession()
    {
        SelectedProfile = Console68000Profile.All[0];
        _machine = CreateMachine(SelectedProfile, _screen);
    }

    public Console68000Profile SelectedProfile { get; private set; }

    int IRasterMachineSession.FrameWidth => FrameWidth;

    int IRasterMachineSession.FrameHeight => FrameHeight;

    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;

    public int ClockHz => SelectedProfile.ClockHz;

    public string CpuArchitecture => "Motorola 68000";

    public string SelectedProfileId => SelectedProfile.Id;

    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
        [.. Console68000Profile.All.Select(p => new EmulatorProfileInfo(p.Id, p.DisplayName))];

    public bool SelectProfile(string profileId)
    {
        if (Console68000Profile.FindById(profileId) is not { } profile)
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
    public void Reconfigure(Console68000Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        lock (_sync)
        {
            TextScreen screen = new();
            _machine = CreateMachine(profile, screen);
            _screen = screen;
            SelectedProfile = profile;
            _pendingInput.Clear();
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
                BreakpointHit = _breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter);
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

    public void LoadProgram(byte[] program, uint loadAddress, uint? startAddress)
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
            List<CpuRegisterSnapshot> registers = [new("PC", (uint)cpu.GetRegister("PC"), 24)];
            for (int index = 0; index < 8; index++)
            {
                registers.Add(new($"D{index}", (uint)cpu.GetRegister($"D{index}"), 32));
                registers.Add(new($"A{index}", (uint)cpu.GetRegister($"A{index}"), 32));
            }
            registers.Add(new("SR", (uint)cpu.GetRegister("SR"), 16));
            registers.Add(new("USP", (uint)cpu.GetRegister("USP"), 32));
            registers.Add(new("SSP", (uint)cpu.GetRegister("SSP"), 32));
            return registers;
        }
    }

    public byte[] ReadMemory(ushort address, int length)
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

    public string DisassembleAt(ushort address, int instructionCount)
    {
        lock (_sync)
        {
            return Disassembler68000.Disassemble(
                address, instructionCount, _machine.Peek, (ushort)_machine.Machine.Cpu.ProgramCounter, _breakpoints);
        }
    }

    public bool ToggleBreakpoint(ushort address)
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

    public IReadOnlyList<ushort> GetBreakpoints()
    {
        lock (_sync)
        {
            return [.. _breakpoints.Order().Select(static address => (ushort)address)];
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            byte[] pending = [.. _pendingInput];

            return JsonSerializer.SerializeToUtf8Bytes(new Console68000SaveState(
                SaveStateVersion, SelectedProfile.Id, TotalCycles, _machine.Capture(),
                _screen.Cells.ToArray(), _screen.CursorColumn, _screen.CursorRow, pending));
        }
    }

    /// <summary>Restores a state. The running machine is replaced only after the whole file was accepted.</summary>
    /// <exception cref="InvalidDataException">The file is not a usable Console 68000 state.</exception>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateFileBytes)
        {
            throw new InvalidDataException("The save state file is too large.");
        }

        try
        {
            Console68000SaveState? state = JsonSerializer.Deserialize<Console68000SaveState>(data);
            if (state is not { Version: SaveStateVersion, Machine: not null, Screen: not null }
                || Console68000Profile.FindById(state.ProfileId) is not { } profile
                || state.Machine.Ram is not { Length: Console68000Machine.RamLength }
                || state.PendingInput is not { Length: <= MaxPendingInput + 1 }
                || state.TotalCycles < 0)
            {
                throw new InvalidDataException("Not a Console 68000 save state.");
            }

            TextScreen screen = new();
            Console68000Machine machine = CreateMachine(profile, screen);
            machine.Restore(state.Machine);

            screen.Restore(state.Screen, state.CursorColumn, state.CursorRow);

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

                TotalCycles = state.TotalCycles;
                BreakpointHit = false;
                _version++;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Not a Console 68000 save state.", ex);
        }
    }

    private static Console68000Machine CreateMachine(Console68000Profile profile, TextScreen screen)
    {
        Console68000Machine machine = Console68000Machine.Create(profile.ClockHz);
        machine.Console.OutputByte += screen.Write;
        return machine;
    }

    // One byte at a time, so that at most one unread byte lives outside the host queue.
    private void FeedInputUnsafe()
    {
        if (!_machine.Console.HasInput && _pendingInput.TryPeek(out byte value) && _machine.Console.TryEnqueueInput(value))
        {
            _ = _pendingInput.Dequeue();
        }
    }

    private void RenderUnsafe(Span<uint> bgra) => TextCellRenderer.Render(
        BuiltInRetroFont.Instance, _screen.Cells, TextScreen.Columns, bgra, Foreground, Background,
        (_screen.CursorRow * TextScreen.Columns) + _screen.CursorColumn);
}
