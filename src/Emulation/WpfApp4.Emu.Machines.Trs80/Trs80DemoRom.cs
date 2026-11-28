namespace WpfApp4.Emu.Machines.Trs80;

/// <summary>
/// A stand-in written for this project, used when no Level II ROM is available: it shows a banner and echoes keys
/// to the screen (unshifted characters, Return and the left arrow as backspace). It is not BASIC.
/// </summary>
public static class Trs80DemoRom
{
    public static byte[] Create()
    {
        byte[] rom = new byte[Trs80Machine.RomLength];
        Array.Fill(rom, (byte)0xFF);
        Code.CopyTo(rom, CodeStart);

        // Power on starts at 0; the RESET button raises NMI at $0066. Both start the demo.
        foreach (int vector in new[] { 0x00, 0x66 })
        {
            rom[vector] = 0xC3;
            rom[vector + 1] = CodeStart;
            rom[vector + 2] = 0x00;
        }

        "TRS-80 DEMO - NO LEVEL II ROM"u8.CopyTo(rom.AsSpan(0xDD));
        KeyCharacters.CopyTo(rom, 0xFA);
        return rom;
    }

    private const int CodeStart = 0x70;

    private static readonly byte[] Code =
    [
        // start: $0070
        0x31, 0x00, 0x50,                   // LD SP,$5000
        0x21, 0xDD, 0x00,                   // LD HL,banner
        0x11, 0x00, 0x3C,                   // LD DE,$3C00
        0x01, 0x1D, 0x00,                   // LD BC,banner length
        0xED, 0xB0,                         // LDIR
        0x21, 0x40, 0x3C,                   // LD HL,$3C40 (cursor)
        // scan: $0081
        0x06, 0x00,                         // LD B,0 (row number)
        0x0E, 0x01,                         // LD C,1 (row select bit)
        // row: $0085
        0x16, 0x38,                         // LD D,$38
        0x59,                               // LD E,C
        0x1A,                               // LD A,(DE)
        0xB7,                               // OR A
        0x20, 0x0A,                         // JR NZ,found
        0x04,                               // INC B
        0xCB, 0x21,                         // SLA C
        0x78,                               // LD A,B
        0xFE, 0x07,                         // CP 7
        0x20, 0xF1,                         // JR NZ,row
        0x18, 0xEB,                         // JR scan
        // found: $0096
        0x1E, 0x00,                         // LD E,0
        // bit: $0098
        0x0F,                               // RRCA
        0x38, 0x03,                         // JR C,decode
        0x1C,                               // INC E
        0x18, 0xFA,                         // JR bit
        // decode: $009E
        0x78,                               // LD A,B
        0x87,                               // ADD A,A
        0x87,                               // ADD A,A
        0x87,                               // ADD A,A
        0x83,                               // ADD A,E
        0x5F,                               // LD E,A
        0x16, 0x00,                         // LD D,0
        0xE5,                               // PUSH HL
        0x21, 0xFA, 0x00,                   // LD HL,keys
        0x19,                               // ADD HL,DE
        0x7E,                               // LD A,(HL)
        0xE1,                               // POP HL
        0xB7,                               // OR A
        0x28, 0x25,                         // JR Z,release
        0xFE, 0x0D,                         // CP 13
        0x20, 0x0A,                         // JR NZ,not return
        0x7D,                               // LD A,L
        0xE6, 0xC0,                         // AND $C0
        0x6F,                               // LD L,A
        0x11, 0x40, 0x00,                   // LD DE,64
        0x19,                               // ADD HL,DE
        0x18, 0x0B,                         // JR wrap
        // notcr: $00BE
        0xFE, 0x08,                         // CP 8
        0x20, 0x05,                         // JR NZ,put
        0x2B,                               // DEC HL
        0x36, 0x20,                         // LD (HL),space
        0x18, 0x02,                         // JR wrap
        // put: $00C7
        0x77,                               // LD (HL),A
        0x23,                               // INC HL
        // wrap: $00C9
        0x7C,                               // LD A,H
        0xFE, 0x3C,                         // CP $3C
        0x38, 0x04,                         // JR C,home
        0xFE, 0x40,                         // CP $40
        0x38, 0x03,                         // JR C,release
        // home: $00D2
        0x21, 0x00, 0x3C,                   // LD HL,$3C00
        // release: $00D5
        0x3A, 0x7F, 0x38,                   // LD A,($387F) (rows 0-6)
        0xB7,                               // OR A
        0x20, 0xFA,                         // JR NZ,release
        0x18, 0xA4,                         // JR scan
    ];

    // One character per matrix position, rows 0-6, bits 0-7; 0 = the demo ignores the key.
    private static readonly byte[] KeyCharacters =
    [
        64, 65, 66, 67, 68, 69, 70, 71,
        72, 73, 74, 75, 76, 77, 78, 79,
        80, 81, 82, 83, 84, 85, 86, 87,
        88, 89, 90, 0, 0, 0, 0, 0,
        48, 49, 50, 51, 52, 53, 54, 55,
        56, 57, 58, 59, 44, 45, 46, 47,
        13, 0, 0, 0, 0, 8, 0, 32,
    ];
}
