namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>
/// Intel 8085: ta sama lista opkodów co 8080 (RIM i SIM zajmują opkody 20h i 30h), inna tablica cykli.
/// Źródło: Intel MCS-85 User's Manual, tabela instrukcji (stany T). 8085 różni się od 8080 tylko dla:
/// MOV r,r' 4 (8080: 5), HLT 5 (7), INR r i DCR r 4 (5), INX i DCX 6 (5), PUSH 12 (11), RST 12 (11), CALL 18 (17),
/// Rcc 6 bez skoku i 12 ze skokiem (5 i 11), Jcc 7 bez skoku i 10 ze skokiem (10 i 10), Ccc 9 bez skoku i 18 ze skokiem (11 i 17),
/// XTHL 16 (18), PCHL 6 (5), SPHL 6 (5). Nieudokumentowane opkody 8085 (DSUB 10, ARHL 7, RDEL 10, LDHI 10, LDSI 10,
/// RSTV 6/12, SHLX 10, LHLX 10, JNK i JK 7/10) mają cykle z MAME <c>i8085.cpp</c> zamiast cykli aliasów 8080.
/// </summary>
public record Intel8085Config : Intel8080Config
{
    public Intel8085Config() : base("Intel 8085", Build())
    {
    }

    /// <summary>Wspólna instancja używana przez <see cref="Intel8085Cpu"/>.</summary>
    public static new Intel8085Config Default { get; } = new();

    private static byte[] Build()
    {
        var t = (byte[])Cycles8080.Clone();
        for (var op = 0x40; op <= 0x7F; op++)
            if (op == 0x76) t[op] = 5;
            else if (((op >> 3) & 7) != 6 && (op & 7) != 6) t[op] = 4; // MOV r,r'; wersje z M (7) bez zmian

        for (var r = 0; r < 8; r++)
            if (r != 6) t[0x04 + (r << 3)] = t[0x05 + (r << 3)] = 4; // INR r, DCR r; wersje z M (10) bez zmian

        for (var p = 0; p < 4; p++)
        {
            t[0x03 + (p << 4)] = t[0x0B + (p << 4)] = 6; // INX, DCX
            t[0xC5 + (p << 4)] = 12; // PUSH
        }

        for (var cc = 0; cc < 8; cc++)
        {
            t[0xC0 | (cc << 3)] = 6; // Rcc; ze skokiem +6 z handlera 8080 daje 12
            t[0xC2 | (cc << 3)] = 7; // Jcc; ze skokiem +3 z handlera 8085 daje 10
            t[0xC4 | (cc << 3)] = 9; // Ccc; ze skokiem +9 z handlera 8085 daje 18
            t[0xC7 | (cc << 3)] = 12; // RST
        }

        t[0xCD] = 18; t[0xE3] = 16; t[0xE9] = 6; t[0xF9] = 6; // CALL, XTHL, PCHL, SPHL
        t[0x08] = 10; t[0x10] = 7; t[0x18] = 10; t[0x28] = 10; t[0x38] = 10; // DSUB, ARHL, RDEL, LDHI, LDSI
        t[0xCB] = 6; t[0xD9] = 10; t[0xDD] = 7; t[0xED] = 10; t[0xFD] = 7; // RSTV, SHLX, JNK, LHLX, JK (skok +3/+6 z handlera)
        return t;
    }
}
