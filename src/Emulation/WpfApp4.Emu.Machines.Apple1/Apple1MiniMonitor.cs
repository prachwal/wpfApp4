namespace WpfApp4.Emu.Machines.Apple1;

/// <summary>
/// A 256-byte stand-in monitor written for these projects: it prints "\FF00", echoes typed keys and shows the
/// prompt again after Return. It lets the machine start when no Woz monitor ROM is available.
/// </summary>
public static class Apple1MiniMonitor
{
    public static byte[] CreateRom()
    {
        byte[] rom = new byte[Apple1Machine.MonitorLength];
        Array.Fill(rom, (byte)0xEA);
        byte[] program =
        [
            0xA9, 0x7F,                         // LDA #$7F
            0x8D, 0x12, 0xD0,                   // STA DSP (sets DDRB)
            0xA9, 0xA7,                         // LDA #$A7
            0x8D, 0x13, 0xD0,                   // STA DSPCR
            0x8D, 0x11, 0xD0,                   // STA KBDCR
            0xA9, 0x5C,                         // LDA #'\'
            0x8D, 0x12, 0xD0,                   // STA DSP
            0xA9, 0x46, 0x8D, 0x12, 0xD0,       // print the address FF00
            0xA9, 0x46, 0x8D, 0x12, 0xD0,
            0xA9, 0x30, 0x8D, 0x12, 0xD0,
            0xA9, 0x30, 0x8D, 0x12, 0xD0,
            0xA9, 0x0D,                         // LDA #$0D
            0x8D, 0x12, 0xD0,                   // STA DSP
            0xAD, 0x11, 0xD0,                   // poll: LDA KBDCR
            0x10, 0xFB,                         // BPL poll
            0xAD, 0x10, 0xD0,                   // LDA KBD
            0x29, 0x7F,                         // AND #$7F
            0xC9, 0x0D,                         // CMP #$0D
            0xF0, 0xD4,                         // BEQ prompt
            0x8D, 0x12, 0xD0,                   // echo: STA DSP
            0x4C, 0x2B, 0xFF,                   // JMP poll
        ];
        program.CopyTo(rom, 0);

        // NMI is unused; RESET and IRQ both start the monitor at $FF00.
        rom[0xFC] = 0x00;
        rom[0xFD] = 0xFF;
        rom[0xFE] = 0x00;
        rom[0xFF] = 0xFF;
        return rom;
    }
}
