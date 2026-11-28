using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Machines.Console6502;

/// <summary>
/// Text-only teaching machine: 6502, RAM at $0000-$7FFF, a two-register console at $D000 (data) and $D001
/// (status) and 8 KiB of firmware at $E000. The firmware is generated here, so no ROM file is needed.
/// </summary>
public sealed class Console6502Machine
{
    public const ushort RamLength = 0x8000;
    public const int DefaultClockHz = 1_000_000;
    private const ushort ConsoleStart = 0xD000;
    private const ushort RomStart = 0xE000;

    private Console6502Machine(Machine machine, ConsolePort console)
    {
        Machine = machine;
        Console = console;
    }

    public Machine Machine { get; }

    public ConsolePort Console { get; }

    public static Console6502Machine Create(int clockHz = DefaultClockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        ConsolePort console = new();
        CompiledMemoryMap bus = new MemoryMapBuilder()
            .Ram(0, RamLength)
            .Device(ConsoleStart, 2, console)
            .Rom(RomStart, CreateFirmware())
            .Build();
        Machine machine = new(new Cpu6502(bus), bus, [console], new MachineTiming(clockHz));
        machine.Reset();
        return new Console6502Machine(machine, console);
    }

    /// <summary>Side-effect free read for debuggers: reading the console registers would consume input, so they read 0.</summary>
    public byte Peek(ushort address) =>
        address is ConsoleStart or ConsoleStart + 1 ? (byte)0 : Machine.Bus.Read(address);

    /// <summary>Copies a raw binary into RAM and sets the program counter. Nothing changes if it does not fit.</summary>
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

        ((IDebuggableCpu)Machine.Cpu).SetRegister("PC", startAddress ?? loadAddress);
    }

    // Prints "READY\r\n", then echoes the input; CR is echoed as CR LF.
    private static byte[] CreateFirmware()
    {
        byte[] rom = new byte[0x2000];
        Array.Fill(rom, (byte)0xEA);
        byte[] code =
        [
            0xA9, 0x52, 0x8D, 0x00, 0xD0, 0xA9, 0x45, 0x8D, 0x00, 0xD0, // LDA #'R', STA $D000; 'E'
            0xA9, 0x41, 0x8D, 0x00, 0xD0, 0xA9, 0x44, 0x8D, 0x00, 0xD0, // 'A', 'D'
            0xA9, 0x59, 0x8D, 0x00, 0xD0, 0xA9, 0x0D, 0x8D, 0x00, 0xD0, // 'Y', CR
            0xA9, 0x0A, 0x8D, 0x00, 0xD0,                               // LF
            0xAD, 0x01, 0xD0, 0x29, 0x01, 0xF0, 0xF9,                   // $E023 poll: wait for input
            0xAD, 0x00, 0xD0, 0xC9, 0x0D, 0xF0, 0x06,                   // read; CR?
            0x8D, 0x00, 0xD0, 0x4C, 0x23, 0xE0,                         // echo; JMP poll
            0xA9, 0x0D, 0x8D, 0x00, 0xD0, 0xA9, 0x0A, 0x8D, 0x00, 0xD0, // CR LF
            0x4C, 0x23, 0xE0,                                           // JMP poll
        ];
        code.CopyTo(rom, 0);
        for (int vector = 0x1FFA; vector < 0x2000; vector += 2)
        {
            rom[vector] = 0x00;
            rom[vector + 1] = RomStart >> 8;
        }

        return rom;
    }
}
