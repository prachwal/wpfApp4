using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Memory;
using Cdp1802Cpu = WpfApp4.Emu.Cpu.Cdp1802.Cpu;

namespace WpfApp4.Emu.Machines.Console1802;

/// <summary>
/// Text-only teaching machine: CDP1802, RAM at $0000-$7FFF, a two-register console at $FF00 (data) and $FF01
/// (status) and 4 KiB of firmware at $F000. The firmware is generated here, so no ROM file is needed.
/// </summary>
public sealed class Console1802Machine
{
    public const ushort RamLength = 0x8000;
    public const int DefaultClockHz = 1_000_000;
    private const ushort ConsoleStart = 0xFF00;
    private const ushort RomStart = 0xF000;

    private Console1802Machine(Machine machine, ConsolePort console)
    {
        Machine = machine;
        Console = console;
    }

    public Machine Machine { get; }

    public ConsolePort Console { get; }

    public static Console1802Machine Create(int clockHz = DefaultClockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        ConsolePort console = new();
        CompiledMemoryMap bus = new MemoryMapBuilder()
            .Ram(0, RamLength)
            .Device(ConsoleStart, 2, console)
            .Rom(RomStart, CreateFirmware())
            .Build();
        Machine machine = new(new Cdp1802Cpu(bus), bus, [console], new MachineTiming(clockHz));
        machine.Reset();
        // The initialization cycle forces X = P = R0 = 0; only after it can the boot entry point be installed.
        // The 1802 has no reset vector: it executes from R0 (P = 0), so boot enters the firmware.
        _ = machine.RunInstruction();
        ((IDebuggableCpu)machine.Cpu).SetRegister("R0", RomStart);
        return new Console1802Machine(machine, console);
    }

    /// <summary>Side-effect free read for debuggers: reading the console registers would consume input, so they read 0.</summary>
    public byte Peek(ushort address) =>
        address is ConsoleStart or ConsoleStart + 1 ? (byte)0 : Machine.Bus.Read(address);

    /// <summary>Copies a raw binary into RAM and points the program counter (R0) at the start. Nothing changes if it does not fit.</summary>
    public void LoadProgram(ushort loadAddress, ReadOnlySpan<byte> program, ushort? startAddress = null)
    {
        if (program.IsEmpty)
        {
            throw new ArgumentException("The program is empty.", nameof(program));
        }

        if (loadAddress >= RamLength || program.Length > RamLength - loadAddress)
        {
            throw new ArgumentOutOfRangeException(nameof(loadAddress), "The program must fit in RAM ($0000-$7FFF).");
        }

        if (startAddress >= RamLength)
        {
            throw new ArgumentOutOfRangeException(nameof(startAddress), "The start address must point to RAM ($0000-$7FFF).");
        }

        for (int index = 0; index < program.Length; index++)
        {
            Machine.Bus.Write((uint)(loadAddress + index), program[index]);
        }

        ((IDebuggableCpu)Machine.Cpu).SetRegister("R0", startAddress ?? loadAddress);
    }

    // Prints "READY\r\n", then echoes the input; CR is echoed as CR LF.
    // R1 = $FF00 (data), R2 = $FF01 (status); R0 is the program counter (P = 0).
    private static byte[] CreateFirmware()
    {
        byte[] rom = new byte[0xF00];
        Array.Fill(rom, (byte)0x00); // IDL filler
        byte[] code =
        [
            0xF8, 0xFF, 0xB1, 0xF8, 0x00, 0xA1,             // LDI #$FF, PHI R1, LDI #$00, PLO R1
            0xF8, 0xFF, 0xB2, 0xF8, 0x01, 0xA2,             // LDI #$FF, PHI R2, LDI #$01, PLO R2
            0xF8, 0x52, 0x51, 0xF8, 0x45, 0x51,             // 'R', 'E'
            0xF8, 0x41, 0x51, 0xF8, 0x44, 0x51,             // 'A', 'D'
            0xF8, 0x59, 0x51,                               // 'Y'
            0xF8, 0x0D, 0x51, 0xF8, 0x0A, 0x51,             // CR, LF
            0x02, 0xFA, 0x01, 0x32, 0x21,                   // poll: LDN R2, ANI #$01, BZ poll
            0x01, 0xFB, 0x0D, 0x32, 0x30,                   // LDN R1, XRI #$0D, BZ crlf
            0xFB, 0x0D, 0x51, 0x30, 0x21,                   // XRI #$0D (restore), STR R1, BR poll
            0xF8, 0x0D, 0x51, 0xF8, 0x0A, 0x51, 0x30, 0x21, // crlf: CR, LF, BR poll
        ];
        code.CopyTo(rom, 0);
        return rom;
    }
}
