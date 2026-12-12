using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.I8080;
using WpfApp4.Emu.Cpu.I8085;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Machines.Cpm;

/// <summary>State of the command processor kept in a save state.</summary>
public sealed record CpmCommandState(string Line, bool Prompted);

/// <summary>
/// A CP/M 2.2 style computer without a BIOS or a bootable disk: 64 KiB RAM, an 8080 or Z80, the BDOS implemented on
/// the host and a small built-in command processor (DIR, TYPE, USER, HELP and running .COM files).
/// </summary>
public sealed class CpmMachine
{
    public const ushort ProgramAddress = 0x0100;

    /// <summary>Word at $0006: the BDOS entry, which is also the top of the memory a program may use.</summary>
    public const ushort BdosAddress = 0xF000;

    public const ushort CommandProcessorAddress = 0xF010;
    public const int MaximumProgramSize = BdosAddress - ProgramAddress;

    private const ushort StackTop = 0xFFFE;
    private const int MaximumLineLength = 126;
    private const int MaximumTypedFileLength = 64 * 1024;
    private const int TrapCycles = 17;

    private readonly IDebuggableCpu _cpu;
    private readonly StringBuilder _line = new();
    private bool _prompted;

    private CpmMachine(Machine machine, IDebuggableCpu cpu, CpmBdos bdos)
    {
        Machine = machine;
        _cpu = cpu;
        Bdos = bdos;
    }

    public Machine Machine { get; }

    public CpmBdos Bdos { get; }

    /// <summary>True while the command processor waits for a command.</summary>
    public bool IsAtPrompt => _cpu.ProgramCounter == CommandProcessorAddress;

    /// <summary>Cold start: the banner and the A&gt; prompt.</summary>
    public static CpmMachine Create(
        CpmProfile profile, Action<byte> consoleOut, Func<byte?> consoleIn, string? driveDirectory = null, Action<byte>? listOut = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        CompiledMemoryMap bus = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        IDebuggableCpu cpu = profile.Cpu switch
        {
            CpmCpu.Z80 => new CpuZ80(bus, new UnconnectedPorts()),
            CpmCpu.I8085 => new Intel8085Cpu(bus, new UnconnectedPorts()),
            _ => new Cpu8080(bus, new UnconnectedPorts()),
        };
        Machine machine = new(cpu, bus, [], new MachineTiming(profile.ClockHz));
        machine.Reset();

        CpmBdos bdos = new(consoleOut, consoleIn, driveDirectory, listOut);
        CpmMachine cpm = new(machine, cpu, bdos);
        machine.Traps.Add(0x0000, cpm.WarmBoot);
        machine.Traps.Add(0x0005, bdos.Handle);
        machine.Traps.Add(BdosAddress, bdos.Handle);
        machine.Traps.Add(CommandProcessorAddress, cpm.CommandProcessor);

        cpm.InitializePageZero();
        bdos.WriteLine($"WpfApp4 CP/M-lite 2.2 ({cpu.Name})");
        cpu.SetRegister("SP", StackTop);
        cpu.SetRegister("PC", CommandProcessorAddress);
        return cpm;
    }

    /// <summary>Copies a .COM image to $0100 and runs it with the given command tail.</summary>
    /// <exception cref="ArgumentException">The image is empty or does not fit below the BDOS.</exception>
    public void StartProgram(ReadOnlySpan<byte> program, string commandTail = "")
    {
        ArgumentNullException.ThrowIfNull(commandTail);
        if (program.IsEmpty || program.Length > MaximumProgramSize)
        {
            throw new ArgumentException($"A .COM program has 1 to {MaximumProgramSize} bytes.", nameof(program));
        }

        for (int i = 0; i < program.Length; i++)
        {
            Write(ProgramAddress + i, program[i]);
        }

        InitializePageZero();
        SetCommandTail(commandTail);

        // The host can load a program while "A>" is on the screen: its output and the next prompt start below.
        if (Bdos.ConsoleColumn != 0)
        {
            Bdos.WriteLine(string.Empty);
        }

        Bdos.Reset();

        // A program that ends with RET returns to address 0, a warm boot.
        Write(StackTop, 0);
        Write(StackTop + 1, 0);
        _line.Clear();
        _prompted = false;
        _cpu.SetRegister("SP", StackTop);
        _cpu.SetRegister("PC", ProgramAddress);
    }

    public CpmCommandState CaptureCommandState() => new(_line.ToString(), _prompted);

    /// <exception cref="InvalidDataException">The state does not come from this command processor.</exception>
    public void RestoreCommandState(CpmCommandState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Line is not { Length: <= MaximumLineLength })
        {
            throw new InvalidDataException("Not a command processor state.");
        }

        _line.Clear().Append(state.Line);
        _prompted = state.Prompted;
    }

    private void InitializePageZero()
    {
        // JMP to the warm boot and to the BDOS: programs read the word at $0006 to size their stack.
        byte[] vectors = [0xC3, 0x00, 0x00, 0x00, 0x00, 0xC3, BdosAddress & 0xFF, BdosAddress >> 8];
        for (int i = 0; i < vectors.Length; i++)
        {
            Write(i, vectors[i]);
        }

        ClearFileControlBlock(0x005C);
        ClearFileControlBlock(0x006C);
        Write(0x0080, 0); // empty command tail; it is also the default DMA address
    }

    private void ClearFileControlBlock(int address)
    {
        for (int offset = 0; offset < 16; offset++)
        {
            Write(address + offset, offset is >= 1 and < 12 ? (byte)' ' : (byte)0);
        }
    }

    private void SetCommandTail(string tail)
    {
        tail = tail.Trim().ToUpperInvariant();
        string text = tail.Length == 0 ? string.Empty : " " + tail;
        text = text[..Math.Min(text.Length, MaximumLineLength)];
        Write(0x0080, (byte)text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            Write(0x0081 + i, (byte)text[i]);
        }

        string[] arguments = tail.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        for (int index = 0; index < Math.Min(2, arguments.Length); index++)
        {
            int block = index == 0 ? 0x005C : 0x006C;
            (string name, string extension) = SplitPattern(arguments[index]);
            for (int i = 0; i < 8; i++)
            {
                Write(block + 1 + i, (byte)(i < name.Length ? name[i] : ' '));
            }

            for (int i = 0; i < 3; i++)
            {
                Write(block + 9 + i, (byte)(i < extension.Length ? extension[i] : ' '));
            }
        }
    }

    // "NAME.EXT" with '*' filling the rest of a field with '?', as the CCP does.
    private static (string Name, string Extension) SplitPattern(string argument)
    {
        if (argument.Length > 1 && argument[1] == ':')
        {
            argument = argument[2..];
        }

        string[] parts = argument.Split('.', 2);
        return (Expand(parts[0], 8), Expand(parts.Length > 1 ? parts[1] : string.Empty, 3));

        static string Expand(string field, int length)
        {
            int star = field.IndexOf('*', StringComparison.Ordinal);
            string expanded = star < 0 ? field : field[..Math.Min(star, length)].PadRight(length, '?');
            return expanded[..Math.Min(expanded.Length, length)].PadRight(length);
        }
    }

    private TrapResult WarmBoot(IDebuggableCpu cpu, IBus bus)
    {
        Bdos.ResetForWarmBoot();
        _line.Clear();
        _prompted = false;
        cpu.SetRegister("SP", StackTop);
        cpu.SetRegister("PC", CommandProcessorAddress);
        return new TrapResult(1);
    }

    // Stays at the same address until a whole line was typed, so waiting for keys costs only emulated cycles.
    private TrapResult CommandProcessor(IDebuggableCpu cpu, IBus bus)
    {
        if (!_prompted)
        {
            if (Bdos.ConsoleColumn != 0)
            {
                Bdos.WriteLine(string.Empty);
            }

            Bdos.WriteConsoleCharacter((byte)'A');
            Bdos.WriteConsoleCharacter((byte)'>');
            _prompted = true;
        }

        while (Bdos.ReadKey() is { } key)
        {
            if (key is 0x0D or 0x0A)
            {
                Bdos.WriteLine(string.Empty);
                string command = _line.ToString();
                _line.Clear();
                _prompted = false;
                Execute(command);
                break;
            }

            if (key is 0x08 or 0x7F)
            {
                if (_line.Length > 0)
                {
                    _line.Length--;
                    Bdos.WriteConsoleCharacter(0x08);
                    Bdos.WriteConsoleCharacter((byte)' ');
                    Bdos.WriteConsoleCharacter(0x08);
                }
            }
            else if (key == 0x03)
            {
                _line.Clear();
                _prompted = false;
                Bdos.WriteLine(string.Empty);
                break;
            }
            else if (key is >= 0x20 and < 0x7F && _line.Length < MaximumLineLength)
            {
                _ = _line.Append((char)key);
                Bdos.WriteConsoleCharacter(key);
            }
        }

        return new TrapResult(TrapCycles);
    }

    private void Execute(string commandLine)
    {
        string[] words = commandLine.Trim().ToUpperInvariant().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return;
        }

        string command = words[0];
        string argument = words.Length > 1 ? words[1].Trim() : string.Empty;
        try
        {
            switch (command)
            {
                case "DIR":
                    ListFiles(argument);
                    break;
                case "TYPE":
                    TypeFile(argument);
                    break;
                case "USER" when int.TryParse(argument, out int user) && Bdos.TrySelectUser(user):
                    break;
                case "HELP":
                    Bdos.WriteLine("DIR [pattern]  TYPE file  USER 0-15  HELP  name [arguments] runs NAME.COM");
                    break;
                case "A:":
                    break;
                default:
                    RunFromDrive(command, argument);
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Bdos.WriteLine("Disk error");
        }
    }

    private void ListFiles(string pattern)
    {
        (string name, string extension) = SplitPattern(pattern.Length == 0 ? "*.*" : pattern);
        IReadOnlyList<string> files = Bdos.FindFiles(name, extension);
        if (files.Count == 0)
        {
            Bdos.WriteLine("No file");
            return;
        }

        StringBuilder line = new();
        for (int i = 0; i < files.Count; i++)
        {
            string[] parts = Path.GetFileName(files[i]).ToUpperInvariant().Split('.', 2);
            _ = line.Append(line.Length == 0 ? "A: " : " : ")
                .Append(parts[0].PadRight(9))
                .Append((parts.Length > 1 ? parts[1] : string.Empty).PadRight(3));
            if (i % 4 == 3 || i == files.Count - 1)
            {
                Bdos.WriteLine(line.ToString().TrimEnd());
                _ = line.Clear();
            }
        }
    }

    private void TypeFile(string fileName)
    {
        if (Bdos.ResolveFileName(fileName) is not { } path || !File.Exists(path))
        {
            Bdos.WriteLine($"{fileName}?");
            return;
        }

        using FileStream stream = File.OpenRead(path);
        int value;
        for (int count = 0; count < MaximumTypedFileLength && (value = stream.ReadByte()) is not (-1 or 0x1A); count++)
        {
            Bdos.WriteConsoleCharacter((byte)value);
        }
    }

    private void RunFromDrive(string command, string arguments)
    {
        string fileName = command.EndsWith(".COM", StringComparison.Ordinal) ? command : command + ".COM";
        if (Bdos.ResolveFileName(fileName) is not { } path || !File.Exists(path))
        {
            Bdos.WriteLine($"{command}?");
            return;
        }

        if (new FileInfo(path).Length is < 1 or > MaximumProgramSize)
        {
            Bdos.WriteLine("Bad load");
            return;
        }

        StartProgram(File.ReadAllBytes(path), arguments);
    }

    private void Write(int address, byte value) => Machine.Bus.Write((uint)address, value);

    private sealed class UnconnectedPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;

        public void Out(ushort port, byte value)
        {
        }
    }
}
