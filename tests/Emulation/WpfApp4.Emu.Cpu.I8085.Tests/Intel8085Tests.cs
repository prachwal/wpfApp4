using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.I8085.Tests;

/// <summary>
/// Intel 8085: RIM/SIM, TRAP i RST 7.5/6.5/5.5, tablica cykli. Źródło oczekiwanych wartości: Intel MCS-85 User's Manual
/// (opis RIM/SIM, rozdział o przerwaniach, tabela instrukcji z liczbą stanów T).
/// </summary>
public sealed class Intel8085Tests
{
    private const int Sp = 0x200;

    // Bity SIM/RIM (MCS-85 manual): 0-2 maski 5.5/6.5/7.5, 3 MSE (SIM) / IE (RIM), 4 R7.5 (SIM) / I5.5 (RIM), 5 - / I6.5, 6 SOE / I7.5, 7 SOD / SID.
    private const byte UnmaskAll = 0x08, MaskAll = 0x0F;

    [Fact]
    public void Rim_Loads_Masks_Ie_Pending_And_Sid()
    {
        var (cpu, bus) = Create();
        Assert.Equal(0x07, Rim(cpu, bus)); // po resecie wszystkie maski ustawione, IE=0, nic nie oczekuje

        for (var mask = 0; mask < 8; mask++)
        {
            Sim(cpu, bus, (byte)(UnmaskAll | mask));
            Assert.Equal(mask, Rim(cpu, bus) & 0x07);
            Assert.Equal((mask & 1) != 0, cpu.Rst55Masked);
            Assert.Equal((mask & 2) != 0, cpu.Rst65Masked);
            Assert.Equal((mask & 4) != 0, cpu.Rst75Masked);
        }

        Sim(cpu, bus, MaskAll);
        Assert.Equal(0, Rim(cpu, bus) & 0x08); // bit 3: IE
        Run(cpu, bus, 0xFB, 0x00); // EI; NOP
        Assert.Equal(0x08, Rim(cpu, bus) & 0x08);
        Run(cpu, bus, 0xF3);
        Assert.Equal(0, Rim(cpu, bus) & 0x08);

        cpu.SetRst55(true);
        Assert.Equal(0x10, Rim(cpu, bus) & 0x70); // bit 4: RST 5.5 oczekuje (wejście, poziom)
        cpu.SetRst65(true);
        Assert.Equal(0x30, Rim(cpu, bus) & 0x70);
        cpu.SetRst75(true);
        Assert.Equal(0x70, Rim(cpu, bus) & 0x70); // bit 6: zatrzask RST 7.5
        cpu.SetRst55(false); cpu.SetRst65(false);
        Assert.Equal(0x40, Rim(cpu, bus) & 0x70); // zatrzask 7.5 trzyma się po opadnięciu wejścia

        Assert.Equal(0, Rim(cpu, bus) & 0x80); // bit 7: SID
        cpu.SidInput = true;
        Assert.Equal(0x80, Rim(cpu, bus) & 0x80);

        Assert.Equal(4, StepCode(cpu, bus, 0x20)); // RIM: 4 stany T
    }

    [Fact]
    public void Sim_Sets_Masks_And_Sod()
    {
        var (cpu, bus) = Create();
        Assert.False(cpu.SodOutput);

        Sim(cpu, bus, 0x08 | 0x05); // MSE, maski 5.5 i 7.5; SOE=0: SOD bez zmian (bit 7 ignorowany)
        Assert.True(cpu.Rst55Masked); Assert.False(cpu.Rst65Masked); Assert.True(cpu.Rst75Masked);
        Assert.False(cpu.SodOutput);

        Sim(cpu, bus, 0xC0); // SOE=1, SOD=1; MSE=0: maski bez zmian
        Assert.True(cpu.SodOutput);
        Assert.Equal(0x05, Rim(cpu, bus) & 0x07);

        Sim(cpu, bus, 0x80); // SOE=0: SOD zostaje
        Assert.True(cpu.SodOutput);

        Sim(cpu, bus, 0x40); // SOE=1, SOD=0
        Assert.False(cpu.SodOutput);

        Assert.Equal(4, StepCode(cpu, bus, 0x30)); // SIM: 4 stany T
    }

    [Fact]
    public void Sim_Mask_Bits_Ignored_When_Bit3_Clear()
    {
        var (cpu, bus) = Create();
        Sim(cpu, bus, 0x08 | 0x02); // maska tylko 6.5
        Sim(cpu, bus, 0x05); // MSE=0: bity 0-2 ignorowane
        Assert.False(cpu.Rst55Masked); Assert.True(cpu.Rst65Masked); Assert.False(cpu.Rst75Masked);
        Sim(cpu, bus, 0x07);
        Assert.Equal(0x02, Rim(cpu, bus) & 0x07);
    }

    [Fact]
    public void Rst75_Is_Edge_Triggered_And_Cleared_By_Sim_Bit4()
    {
        var (cpu, bus) = Create();
        EnableInterrupts(cpu, bus);

        cpu.SetRst75(true);
        var service = cpu.Step();
        Assert.Equal(12, service.Cycles); // jak RST: 12 stanów T
        Assert.Equal(0x3C, cpu.GetRegister("PC"));
        Assert.Equal(Sp - 2, cpu.GetRegister("SP"));
        Assert.Equal(0x05, bus.Memory[Sp - 2]); Assert.Equal(0x01, bus.Memory[Sp - 1]); // adres powrotu 0105h
        Assert.Equal(0, Rim(cpu, bus) & 0x48); // IE wyłączone, zatrzask skasowany przez obsługę

        EnableInterrupts(cpu, bus);
        Assert.Equal(4, cpu.Step().Cycles); // wejście nadal wysokie, ale zbocze już obsłużone
        cpu.SetRst75(false); cpu.SetRst75(true); // nowe zbocze
        Assert.Equal(0x3C, ServicedVector(cpu));

        // Zatrzask łapie zbocze także przy masce i czeka na odmaskowanie.
        cpu.SetRst75(false);
        Sim(cpu, bus, MaskAll);
        EnableInterrupts(cpu, bus, keepMasks: true);
        cpu.SetRst75(true);
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x40, Rim(cpu, bus) & 0x40);
        Sim(cpu, bus, UnmaskAll);
        Assert.Equal(0x3C, ServicedVector(cpu));

        // SIM bit 4 kasuje oczekujące żądanie przed obsługą.
        cpu.SetRst75(false);
        Sim(cpu, bus, MaskAll);
        EnableInterrupts(cpu, bus, keepMasks: true);
        cpu.SetRst75(true);
        Sim(cpu, bus, 0x10 | MaskAll);
        Assert.Equal(0, Rim(cpu, bus) & 0x40);
        Sim(cpu, bus, UnmaskAll);
        Assert.Equal(4, cpu.Step().Cycles);
    }

    [Fact]
    public void Rst65_And_Rst55_Are_Level_Sensitive_And_Respect_Masks()
    {
        var (cpu, bus) = Create();
        EnableInterrupts(cpu, bus);
        Sim(cpu, bus, 0x08 | 0x02); // 6.5 zamaskowane
        cpu.SetRst65(true);
        Assert.Equal(4, cpu.Step().Cycles); // zamaskowane
        cpu.SetRst55(true);
        Assert.Equal(0x2C, ServicedVector(cpu)); // 5.5 wchodzi
        cpu.SetRst55(false);

        EnableInterrupts(cpu, bus); // odmaskowuje wszystko: 6.5 nadal wysokie
        Assert.Equal(0x34, ServicedVector(cpu));
    }

    [Fact]
    public void Rst55_Level_Reenters_After_Ei_While_Input_Stays_High()
    {
        var (cpu, bus) = Create();
        EnableInterrupts(cpu, bus);
        cpu.SetRst55(true);
        Assert.Equal(0x2C, ServicedVector(cpu));
        EnableInterrupts(cpu, bus);
        Assert.Equal(0x2C, ServicedVector(cpu)); // poziom nadal wysoki: bez zbocza wchodzi znowu
        cpu.SetRst55(false);
        EnableInterrupts(cpu, bus);
        Assert.Equal(4, cpu.Step().Cycles);
    }

    [Fact]
    public void Trap_Is_Not_Maskable_And_Has_Highest_Priority()
    {
        // Nie wymaga IE, ignoruje maski: wektor 0024h, 12 stanów T.
        var (cpu, bus) = Create();
        cpu.SetTrap(true);
        var service = cpu.Step();
        Assert.Equal(12, service.Cycles);
        Assert.Equal(0x24, cpu.GetRegister("PC"));
        Assert.Equal(Sp - 2, cpu.GetRegister("SP"));

        // TRAP reaguje na zbocze i poziom (MCS-85): bez nowego zbocza poziom wysoki nie wchodzi drugi raz.
        EnableInterrupts(cpu, bus);
        Assert.Equal(4, cpu.Step().Cycles);

        // Krótki impuls, który opadł przed obsługą, nie jest rozpoznany.
        var (pulse, _) = Create();
        pulse.SetTrap(true); pulse.SetTrap(false);
        Assert.Equal(4, pulse.Step().Cycles);

        // RaiseNmi() to impuls TRAP.
        var (nmi, _) = Create();
        nmi.RaiseNmi();
        Assert.Equal(12, nmi.Step().Cycles);
        Assert.Equal(0x24, nmi.GetRegister("PC"));

        // Priorytet: TRAP > RST 7.5 > RST 6.5 > RST 5.5 > INTR; każda obsługa wyłącza IE, więc przed następną jest EI w procedurze.
        var (all, abus) = Create();
        foreach (var vector in new[] { 0x24, 0x3C, 0x34, 0x2C, 0x10 })
            abus.Memory[vector] = 0xFB; // EI w każdej procedurze, potem NOP z pamięci
        EnableInterrupts(all, abus);
        all.RaiseInterrupt(0xD7); // INTR: RST 2 (0010h)
        all.SetRst55(true); all.SetRst65(true); all.SetRst75(true); all.SetTrap(true);
        var order = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            var vector = ServicedVector(all);
            order.Add(vector);
            if (vector == 0x24) all.SetTrap(false);
            if (vector == 0x34) all.SetRst65(false); // poziomy RST 6.5 i 5.5 trzeba opuścić, inaczej wchodzą znowu
            if (vector == 0x2C) all.SetRst55(false);
            all.Step(); all.Step(); // EI, NOP z pamięci pod wektorem
        }

        Assert.Equal([0x24L, 0x3CL, 0x34L, 0x2CL, 0x10L], order);
    }

    [Fact]
    public void Trap_Disables_Ie_But_Rim_Bit3_Shows_State_Before_Trap()
    {
        var (cpu, bus) = Create();
        EnableInterrupts(cpu, bus);
        cpu.SetRst55(true); // przyjęłoby się, gdyby IE zostało włączone
        cpu.SetTrap(true);
        cpu.Step(); // TRAP: wektor 0024h, IE wyłączone
        Assert.Equal(0x24, cpu.GetRegister("PC"));
        bus.Memory[0x24] = 0x20; // RIM w procedurze TRAP
        Assert.Equal(4, cpu.Step().Cycles); // RST 5.5 nie weszło: IE wyłączone
        Assert.Equal(0x25, cpu.GetRegister("PC"));
        Assert.Equal(0x08, cpu.GetRegister("A") & 0x08); // IE sprzed TRAP

        var (off, obus) = Create(); // TRAP przy wyłączonym IE: RIM pokazuje 0
        off.SetTrap(true); off.Step();
        obus.Memory[0x24] = 0x20;
        off.Step();
        Assert.Equal(0, off.GetRegister("A") & 0x08);
    }

    [Fact]
    public void Intr_Keeps_8080_Behaviour_With_8085_Cycles()
    {
        var (cpu, bus) = Create();
        EnableInterrupts(cpu, bus);
        cpu.RaiseInterrupt(0xCD, 0x00, 0x50); // CALL 5000h z magistrali danych
        var service = cpu.Step();
        Assert.Equal(18, service.Cycles);
        Assert.Equal(0x5000, cpu.GetRegister("PC"));
        Assert.Equal(0x05, bus.Memory[Sp - 2]);

        var (masked, mbus) = Create(); // maski RST x.5 nie wpływają na INTR
        EnableInterrupts(masked, mbus, keepMasks: true);
        masked.RaiseInterrupt(0xD7);
        Assert.Equal(12, masked.Step().Cycles);
        Assert.Equal(0x10, masked.GetRegister("PC"));
    }

    [Fact]
    public void Rst_Interrupt_Wakes_Cpu_From_Hlt()
    {
        var (cpu, bus) = Create();
        EnableInterrupts(cpu, bus);
        bus.Memory[0x105] = 0x76; // HLT
        cpu.SetRegister("PC", 0x105);
        Assert.True(cpu.Step().Halted);
        Assert.True(cpu.Halted);
        cpu.SetRst65(true);
        Assert.False(cpu.Halted);
        Assert.False(cpu.Step().Halted);
        Assert.Equal(0x34, cpu.GetRegister("PC"));
        Assert.Equal(0x06, bus.Memory[Sp - 2]); // adres powrotu za HLT
    }

    [Fact]
    public void Ei_Cost_Matches_Config_And_Delays_Interrupt_By_One_Instruction()
    {
        var (cpu, bus) = Create();
        Sim(cpu, bus, UnmaskAll);
        cpu.SetRegister("PC", 0x100);
        bus.Memory[0x100] = 0xFB; bus.Memory[0x101] = 0x00; bus.Memory[0x102] = 0x00;
        cpu.SetRst55(true);
        Assert.Equal(cpu.Config.OpcodeCycles[0xFB], cpu.Step().Cycles);
        Assert.Equal(4, cpu.Step().Cycles); // NOP pod 0101h wykonuje się przed przerwaniem
        Assert.Equal(0x101 + 1, cpu.GetRegister("PC"));
        Assert.Equal(12, cpu.Step().Cycles);
        Assert.Equal(0x2C, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Cycle_Table_Differs_From_8080_Only_For_Documented_Opcodes()
    {
        // MCS-85 User's Manual, tabela instrukcji (stany T), tylko opkody, w których 8085 różni się od 8080:
        //   MOV r,r' 4 (8080: 5)     HLT 5 (7)           INR r / DCR r 4 (5)    INX / DCX 6 (5)      PUSH 12 (11)
        //   Rcc 6/12 (5/11)          Jcc 7/10 (10/10)    Ccc 9/18 (11/17)       CALL 18 (17)         RST 12 (11)
        //   XTHL 16 (18)             PCHL 6 (5)          SPHL 6 (5)
        // Reszta (MOV r,M / M,r 7, MVI, LXI, LDA/STA 13, LHLD/SHLD 16, POP 10, RET 10, JMP 10, DAD 10, XCHG 4, IN/OUT 10, RIM/SIM/NOP/EI/DI 4...) jest taka sama.
        var table = new Intel8085Config().OpcodeCycles;
        var table8080 = new Intel8080Config().OpcodeCycles;
        var expected = Expected8085();

        for (var opcode = 0; opcode < 256; opcode++)
            Assert.True(expected[opcode] == table[opcode], $"opkod {opcode:X2}: {table[opcode]} != {expected[opcode]}");

        var differing = Enumerable.Range(0, 256).Where(op => table[op] != table8080[op]).ToArray();
        // 49 MOV + HLT + 14 INR/DCR + 8 INX/DCX + 4 PUSH + 8 Rcc + 8 Jcc + 8 Ccc + 8 RST + CALL + XTHL + PCHL + SPHL
        // + 9 nieudokumentowanych 8085 (08, 10, 18, 28, 38, CB, DD, ED, FD; D9 SHLX ma ten sam czas co alias RET).
        Assert.Equal(121, differing.Length);
        Assert.Equal(4, table[0x40]); Assert.Equal(7, table[0x46]); Assert.Equal(7, table[0x70]); Assert.Equal(5, table[0x76]);
        Assert.Equal(4, table[0x04]); Assert.Equal(10, table[0x34]); Assert.Equal(6, table[0x03]); Assert.Equal(12, table[0xC5]);
        Assert.Equal(10, table[0xC1]); Assert.Equal(10, table[0xC9]); Assert.Equal(10, table[0xC3]); Assert.Equal(10, table[0x09]);
        Assert.Equal(4, table[0x20]); Assert.Equal(4, table[0x30]); Assert.Equal(4, table[0xEB]); Assert.Equal(16, table[0x2A]);
        Assert.Equal(16, table[0xE3]); Assert.Equal(6, table[0xE9]); Assert.Equal(6, table[0xF9]); Assert.Equal(18, table[0xCD]);
    }

    [Fact]
    public void Conditional_Jump_Call_Return_Cycles_Match_Manual_Taken_And_Not_Taken()
    {
        for (var condition = 0; condition < 8; condition++)
            foreach (var taken in new[] { false, true })
            {
                byte[] masks = [0x40, 0x40, 0x01, 0x01, 0x04, 0x04, 0x80, 0x80];
                var flagSet = taken == (condition % 2 == 1);
                var flags = (byte)(flagSet ? masks[condition] | 0x02 : 0x02);

                var (jcc, jbus) = Create(); jcc.SetRegister("F", flags);
                Assert.Equal(taken ? 10 : 7, StepCode(jcc, jbus, (byte)(0xC2 | condition << 3), 0x00, 0x30));
                Assert.Equal(taken ? 0x3000 : 0x103, jcc.GetRegister("PC"));

                var (ccc, cbus) = Create(); ccc.SetRegister("F", flags);
                Assert.Equal(taken ? 18 : 9, StepCode(ccc, cbus, (byte)(0xC4 | condition << 3), 0x00, 0x30));
                Assert.Equal(taken ? 0x3000 : 0x103, ccc.GetRegister("PC"));
                Assert.Equal(taken ? Sp - 2 : Sp, ccc.GetRegister("SP"));
                if (taken) Assert.Equal(0x03, cbus.Memory[Sp - 2]);

                var (rcc, rbus) = Create(); rcc.SetRegister("F", flags);
                rbus.Memory[Sp] = 0x34; rbus.Memory[Sp + 1] = 0x12;
                Assert.Equal(taken ? 12 : 6, StepCode(rcc, rbus, (byte)(0xC0 | condition << 3)));
                Assert.Equal(taken ? 0x1234 : 0x101, rcc.GetRegister("PC"));
            }
    }

    [Fact]
    public void RaiseNmi_Traps_Even_When_Masked_Rst65_Is_Held_High()
    {
        var (cpu, _) = Create();
        cpu.SetRst65(true); // wszystkie maski ustawione po resecie, IE wyłączone: bramka kroku jest już wysoka
        Assert.Equal(4, cpu.Step().Cycles);

        cpu.RaiseNmi(); // także przez IInterruptible
        ((IInterruptible)cpu).RaiseNmi();
        var service = cpu.Step();

        Assert.Equal(12, service.Cycles);
        Assert.Equal(0x24, cpu.GetRegister("PC"));
        Assert.Equal(4, cpu.Step().Cycles); // jedno żądanie, obsłużone raz
    }

    [Fact]
    public void RaiseNmi_With_Rst75_Latch_Pending_Traps_First_And_Latch_Survives()
    {
        var (cpu, bus) = Create();
        EnableInterrupts(cpu, bus);
        cpu.SetRst75(true);
        ((IInterruptible)cpu).RaiseNmi();

        Assert.Equal(0x24, ServicedVector(cpu)); // TRAP ma pierwszeństwo przed RST 7.5
        Assert.Equal(0x40, Rim(cpu, bus) & 0x40); // zatrzask 7.5 przetrwał
        EnableInterrupts(cpu, bus);
        Assert.Equal(0x3C, ServicedVector(cpu));
    }

    [Fact]
    public void SetTrap_Low_Cancels_Only_The_Line_Latch_Not_A_RaiseNmi_Pulse()
    {
        var (pulse, _) = Create();
        pulse.RaiseNmi(); pulse.SetTrap(true); pulse.SetTrap(false); // opadnięcie linii nie kasuje impulsu bez linii
        Assert.Equal(12, pulse.Step().Cycles);
        Assert.Equal(0x24, pulse.GetRegister("PC"));
        Assert.Equal(4, pulse.Step().Cycles); // zatrzask linii i impuls to jedna obsługa TRAP

        var (line, _) = Create();
        line.SetTrap(true); line.SetTrap(false); // sama linia: impuls krótszy niż obsługa przepada
        Assert.Equal(4, line.Step().Cycles);
    }

    [Fact]
    public void Rim_Bit3_After_Trap_Shows_Pre_Trap_Ie_Until_Ei_Or_Di()
    {
        // IE było włączone: RIM w procedurze TRAP pokazuje 1; po DI czyta bieżące IE (0), nie zapamiętane 1.
        var (cpu, bus) = Create();
        EnableInterrupts(cpu, bus);
        cpu.SetTrap(true); cpu.Step();
        Assert.Equal(8, Rim(cpu, bus) & 8);
        Run(cpu, bus, 0xF3);
        Assert.Equal(0, Rim(cpu, bus) & 8);

        // IE było wyłączone: RIM pokazuje 0; po EI i jednej instrukcji czyta bieżące IE (1), nie zapamiętane 0.
        var (off, obus) = Create();
        off.SetTrap(true); off.Step();
        Assert.Equal(0, Rim(off, obus) & 8);
        Run(off, obus, 0xFB, 0x00);
        Assert.Equal(8, Rim(off, obus) & 8);
    }

    [Fact]
    public void Rim_Directly_After_Ei_Reads_Ie_Clear_Because_Of_One_Instruction_Delay()
    {
        var (cpu, bus) = Create();
        Assert.Equal(0, Run(cpu, bus, 0xFB, 0x20) & 8); // EI; RIM: RIM jest instrukcją w oknie opóźnienia
        Assert.Equal(8, Rim(cpu, bus) & 8); // następna instrukcja już widzi IE=1
    }

    [Fact]
    public void Step_Cycles_Equal_Literal_Manual_T_States_For_Differing_And_Neighbouring_Opcodes()
    {
        // Liczby stanów T przepisane z tabeli instrukcji MCS-85 User's Manual, jawną listą (bez wzorów z kodu produkcyjnego).
        (int[] Opcodes, int Cycles)[] groups =
        [
            ([0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0x47, 0x48, 0x49, 0x4A, 0x4B, 0x4C, 0x4D, 0x4F, 0x50, 0x51, 0x52, 0x53, 0x54, 0x55, 0x57,
              0x58, 0x59, 0x5A, 0x5B, 0x5C, 0x5D, 0x5F, 0x60, 0x61, 0x62, 0x63, 0x64, 0x65, 0x67, 0x68, 0x69, 0x6A, 0x6B, 0x6C, 0x6D, 0x6F,
              0x78, 0x79, 0x7A, 0x7B, 0x7C, 0x7D, 0x7F], 4), // MOV r,r'
            ([0x46, 0x4E, 0x56, 0x5E, 0x66, 0x6E, 0x7E, 0x70, 0x71, 0x72, 0x73, 0x74, 0x75, 0x77], 7), // MOV r,M i MOV M,r
            ([0x76], 5), // HLT
            ([0x04, 0x0C, 0x14, 0x1C, 0x24, 0x2C, 0x3C, 0x05, 0x0D, 0x15, 0x1D, 0x25, 0x2D, 0x3D], 4), // INR r, DCR r
            ([0x34, 0x35], 10), // INR M, DCR M
            ([0x03, 0x13, 0x23, 0x33, 0x0B, 0x1B, 0x2B, 0x3B], 6), // INX, DCX
            ([0xC5, 0xD5, 0xE5, 0xF5], 12), // PUSH
            ([0xC1, 0xD1, 0xE1, 0xF1], 10), // POP
            ([0xC7, 0xCF, 0xD7, 0xDF, 0xE7, 0xEF, 0xF7, 0xFF], 12), // RST
            ([0xCD], 18), // CALL
            ([0xE3], 16), // XTHL
            ([0xE9, 0xF9], 6), // PCHL, SPHL
            ([0xC9, 0xC3, 0x09, 0x19, 0x29, 0x39, 0x01, 0x11, 0x21, 0x31, 0xDB, 0xD3], 10), // RET, JMP, DAD, LXI, IN, OUT
            ([0x3A, 0x32], 13), // LDA, STA
            ([0x2A, 0x22], 16), // LHLD, SHLD
            ([0xEB, 0x00, 0x20, 0x30, 0xFB, 0xF3, 0x80, 0x07, 0x27, 0x2F, 0x37, 0x3F], 4), // XCHG, NOP, RIM, SIM, EI, DI, ADD B, RLC, DAA, CMA, STC, CMC
            ([0x06, 0x0A, 0x02, 0x86, 0xC6], 7), // MVI B, LDAX, STAX, ADD M, ADI
            ([0x36], 10), // MVI M
        ];
        foreach (var (opcodes, cycles) in groups)
            foreach (var opcode in opcodes)
            {
                var (cpu, bus) = Create();
                Assert.True(cycles == StepCode(cpu, bus, (byte)opcode, 0x00, 0x30), $"opkod {opcode:X2}: oczekiwano {cycles} T");
            }

        // (opkod, T przy wyzerowanych flagach, T przy ustawionych flagach); flagi wyzerowane spełniają NZ, NC, PO, P; ustawione Z, C, PE, M.
        (int Opcode, int Clear, int Set)[] conditional =
        [
            (0xC2, 10, 7), (0xCA, 7, 10), (0xD2, 10, 7), (0xDA, 7, 10), (0xE2, 10, 7), (0xEA, 7, 10), (0xF2, 10, 7), (0xFA, 7, 10), // Jcc
            (0xC4, 18, 9), (0xCC, 9, 18), (0xD4, 18, 9), (0xDC, 9, 18), (0xE4, 18, 9), (0xEC, 9, 18), (0xF4, 18, 9), (0xFC, 9, 18), // Ccc
            (0xC0, 12, 6), (0xC8, 6, 12), (0xD0, 12, 6), (0xD8, 6, 12), (0xE0, 12, 6), (0xE8, 6, 12), (0xF0, 12, 6), (0xF8, 6, 12), // Rcc
        ];
        foreach (var (opcode, clear, set) in conditional)
        {
            var (a, abus) = Create(); a.SetRegister("F", 0x02);
            Assert.True(clear == StepCode(a, abus, (byte)opcode, 0x00, 0x30), $"opkod {opcode:X2}, flagi 0: oczekiwano {clear} T");
            var (b, bbus) = Create(); b.SetRegister("F", 0xD7);
            Assert.True(set == StepCode(b, bbus, (byte)opcode, 0x00, 0x30), $"opkod {opcode:X2}, flagi 1: oczekiwano {set} T");
        }
    }

    [Fact]
    public void Intel8085Cpu_Does_Not_Duplicate_8080_Execute_Body()
    {
        Assert.True(typeof(Intel8085Cpu).IsSealed);
        Assert.Equal(typeof(Intel8080Cpu), typeof(Intel8085Cpu).BaseType);
        Assert.Equal("Intel 8085", new Intel8085Config().Name);

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "src", "Emulation", "WpfApp4.Emu.Cpu.I8085")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        var source = Path.Combine(directory.FullName, "src", "Emulation", "WpfApp4.Emu.Cpu.I8085", "Intel8085Cpu.cs");
        var lines = File.ReadAllLines(source).Length;
        Assert.True(lines <= 120, $"Intel8085Cpu.cs ma {lines} linii (limit 120)");
    }

    [Fact]
    public void Step_Does_Not_Allocate_With_Rst_Trap_And_Intr_Traffic()
    {
        // Pętla EI; NOP; RIM; JMP 0 z impulsami RST 7.5, poziomem 5.5, TRAP i INTR; procedury wektorów: EI; RET.
        var (cpu, bus) = Create();
        byte[] loop = [0xFB, 0x00, 0x20, 0xC3, 0x00, 0x00];
        loop.CopyTo(bus.Memory, 0);
        foreach (var vector in new[] { 0x24, 0x2C, 0x3C, 0x10 }) { bus.Memory[vector] = 0xFB; bus.Memory[vector + 1] = 0xC9; }
        cpu.SetRegister("SP", 0x8000);
        Sim(cpu, bus, UnmaskAll);
        cpu.SetRegister("PC", 0);

        void Drive(int i)
        {
            if (i % 40 == 0) { cpu.SetRst75(false); cpu.SetRst75(true); }
            if (i % 55 == 0) cpu.SetRst55(i % 110 == 0);
            if (i % 70 == 0) { cpu.SetTrap(false); cpu.SetTrap(true); }
            if (i % 90 == 0) cpu.RaiseInterrupt(0xD7);
            cpu.Step();
        }

        for (var i = 0; i < 50_000; i++) Drive(i);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 200_000; i++) Drive(i);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(cpu.TotalCycles > 0);
    }

    [Fact]
    public void Capture_Restore_Keeps_Masks_And_Sod()
    {
        var (cpu, bus) = Create();
        Sim(cpu, bus, 0xC0 | UnmaskAll | 0x03); // SOD=1, maski 5.5 i 6.5
        cpu.SetRst75(true); // zatrzask 7.5 oczekuje
        cpu.SetRst55(true);
        var snapshot = cpu.Capture();

        var (restored, rbus) = Create();
        restored.Restore(snapshot);

        Assert.True(restored.SodOutput);
        Assert.True(restored.Rst55Masked); Assert.True(restored.Rst65Masked); Assert.False(restored.Rst75Masked);
        Assert.Equal(cpu.Capture().State, restored.Capture().State);
        Assert.Equal(0x03 | 0x10 | 0x40, Rim(restored, rbus) & 0x7F);

        var good = snapshot.State;
        var bad = good[..^1];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(13), bad.Length - (8 + 2 + 3 + 4));
        Assert.Throws<ArgumentException>(() => restored.Restore(new CpuSnapshot(snapshot.CpuName, snapshot.FormatVersion, bad)));
        Assert.Equal(0x03 | 0x10 | 0x40, Rim(restored, rbus) & 0x7F); // nieudane Restore nie zmienia stanu

        Assert.Throws<ArgumentException>(() => new Intel8080Cpu(new Ram(), new NullPorts()).Restore(snapshot)); // inna nazwa rdzenia

        // TRAP z linii i impuls RaiseNmi czekają na obsługę: oba zatrzaski w migawce.
        var (pending, pbus) = Create();
        pending.SetTrap(true); pending.RaiseNmi();
        var (pendingRestored, _) = Create();
        pendingRestored.Restore(pending.Capture());
        Assert.Equal(pending.Capture().State, pendingRestored.Capture().State);
        Assert.Equal(12, pendingRestored.Step().Cycles);
        Assert.Equal(0x24, pendingRestored.GetRegister("PC"));
        pendingRestored.SetTrap(false); // po przywróceniu linia TRAP opada; zatrzaski już zdjęte obsługą
        Assert.Equal(4, pendingRestored.Step().Cycles);

        // Po obsłudze TRAP przy włączonym IE (świeży CPU: linia TRAP opadła, więc zbocze jest prawdziwe): TrapSaved i IeSaved w migawce.
        var (served, vbus) = Create();
        EnableInterrupts(served, vbus);
        served.SetTrap(true);
        Assert.Equal(12, served.Step().Cycles);
        var state = served.Capture().State;
        Assert.Equal(0x0C, state[^2] & 0x0C); // bity 2 (TrapSaved) i 3 (IeSaved) bajtu stanu 8085 (przedostatni; ostatni to surowe flagi)
        var (savedRestored, sbus) = Create();
        savedRestored.Restore(served.Capture());
        Assert.Equal(served.Capture().State, savedRestored.Capture().State);
        Assert.Equal(8, Rim(savedRestored, sbus) & 8); // zapamiętane IE=1, a bieżące IE=0 (obsługa TRAP je wyłączyła)
    }

    [Fact]
    public void Restore_Recomputes_Gate_So_Pulse_Is_Serviced_Even_If_Header_Has_NmiPending_Clear()
    {
        var (cpu, _) = Create();
        cpu.RaiseNmi();
        var state = (byte[])cpu.Capture().State.Clone();
        state[12] = 0; // nagłówek bazy: NmiPending=0, a zatrzask impulsu w stanie 8085 ustawiony
        var (restored, _) = Create();

        restored.Restore(new CpuSnapshot(cpu.Name, 1, state));

        Assert.True(restored.NmiPending);
        Assert.Equal(12, restored.Step().Cycles);
        Assert.Equal(0x24, restored.GetRegister("PC"));
    }

    [Fact]
    public void Restore_Rejects_Reserved_State_Bits_Without_Changing_State()
    {
        var (cpu, bus) = Create();
        Sim(cpu, bus, 0x08 | 0x01);
        var good = cpu.Capture();
        foreach (var bit in new byte[] { 0x20, 0x40, 0x80 })
        {
            var bad = (byte[])good.State.Clone();
            bad[^2] |= bit; // bajt stanu 8085: bity 5-7 zarezerwowane
            Assert.Throws<ArgumentException>(() => cpu.Restore(new CpuSnapshot(good.CpuName, good.FormatVersion, bad)));
        }

        Assert.Equal(good.State, cpu.Capture().State);
        Assert.Equal(1, Rim(cpu, bus) & 7);
    }

    [Fact]
    public void Reset_Masks_All_Clears_Latch_And_Sod()
    {
        var (cpu, bus) = Create();
        Sim(cpu, bus, 0xC0 | UnmaskAll);
        cpu.SetRst75(true);
        cpu.SetTrap(true);

        cpu.Reset();

        Assert.True(cpu.Rst55Masked && cpu.Rst65Masked && cpu.Rst75Masked);
        Assert.False(cpu.SodOutput);
        Assert.Equal(0x07, Rim(cpu, bus));
        Assert.Equal(4, cpu.Step().Cycles); // zatrzask 7.5 i TRAP skasowane
    }

    [Fact]
    public void Differential_Matches_Intel8080Cpu_For_Common_Opcodes()
    {
        var table = new Intel8085Config().OpcodeCycles;
        var table8080 = new Intel8080Config().OpcodeCycles;
        string[] names = ["A", "B", "C", "D", "E", "H", "L", "SP", "PC", "F"];
        for (var seed = 0; seed < 100; seed++)
        {
            var random = new Random(seed);
            var program = new byte[DiffRam.Size];
            random.NextBytes(program);
            for (var i = 0; i < program.Length; i++)
                if (program[i] is 0x20 or 0x30 or 0x76
                    or 0x08 or 0x10 or 0x18 or 0x28 or 0x38 or 0xCB or 0xD9 or 0xDD or 0xED or 0xFD)
                    program[i] = 0x00; // RIM/SIM (8085 inaczej), HLT (stoi) i nieudokumentowane opkody 8085 (8085 inaczej niż 8080)

            DiffRam busA = new(program), busB = new(program);
            var portsA = new DiffPorts(); var portsB = new DiffPorts();
            var cpu = new Intel8085Cpu(busA, portsA);
            var reference = new Intel8080Cpu(busB, portsB);
            foreach (var name in names)
            {
                if (name == "PC") continue;
                var value = random.Next(0x10000);
                cpu.SetRegister(name, value); reference.SetRegister(name, value);
            }

            for (var step = 0; step < 1500; step++)
            {
                var pc = (int)reference.ProgramCounter & (DiffRam.Size - 1);
                var opcode = busB.Memory[pc];
                // Nieudokumentowane opkody 8085 różnią się od aliasów 8080; adresy powrotu mogą je wstrzyknąć
                // do pamięci, więc neutralizowane są przy każdym pobraniu, na obu magistralach.
                if (opcode is 0x08 or 0x10 or 0x18 or 0x28 or 0x38 or 0xCB or 0xD9 or 0xDD or 0xED or 0xFD)
                    busA.Memory[pc] = busB.Memory[pc] = 0x00;
                var expected = reference.Step();
                var actual = cpu.Step();
                if (table[opcode] == table8080[opcode])
                    Assert.True(expected.Cycles == actual.Cycles, $"seed {seed} step {step} op {opcode:X2}: cykle {actual.Cycles} != {expected.Cycles}");
                foreach (var name in names)
                    Assert.True(reference.GetRegister(name) == cpu.GetRegister(name), $"seed {seed} step {step} op {opcode:X2}: {name}");
            }

            Assert.True(busB.Memory.AsSpan().SequenceEqual(busA.Memory), $"seed {seed}: pamięć różna");
            Assert.True(portsA.Hash == portsB.Hash && portsA.Count == portsB.Count, $"seed {seed}: porty różne");
        }
    }

    private static byte[] Expected8085()
    {
        var t = new Intel8080Config().OpcodeCycles.ToArray();
        for (var op = 0x40; op <= 0x7F; op++)
        {
            if (op == 0x76) t[op] = 5;
            else if (((op >> 3) & 7) != 6 && (op & 7) != 6) t[op] = 4;
        }

        for (var r = 0; r < 8; r++)
        {
            if (r == 6) continue;
            t[0x04 + r * 8] = 4; t[0x05 + r * 8] = 4;
        }

        for (var p = 0; p < 4; p++)
        {
            t[0x03 + p * 16] = 6; t[0x0B + p * 16] = 6; t[0xC5 + p * 16] = 12;
        }

        for (var cc = 0; cc < 8; cc++)
        {
            t[0xC0 | cc << 3] = 6; t[0xC2 | cc << 3] = 7; t[0xC4 | cc << 3] = 9; t[0xC7 | cc << 3] = 12;
        }

        t[0xCD] = 18; t[0xE3] = 16; t[0xE9] = 6; t[0xF9] = 6;
        t[0x08] = 10; t[0x10] = 7; t[0x18] = 10; t[0x28] = 10; t[0x38] = 10; // DSUB, ARHL, RDEL, LDHI, LDSI
        t[0xCB] = 6; t[0xD9] = 10; t[0xDD] = 7; t[0xED] = 10; t[0xFD] = 7; // RSTV, SHLX, JNK, LHLX, JK
        return t;
    }

    private static (Intel8085Cpu Cpu, Ram Bus) Create()
    {
        var bus = new Ram();
        var cpu = new Intel8085Cpu(bus, new NullPorts());
        cpu.SetRegister("SP", Sp);
        return (cpu, bus);
    }

    /// <summary>Wykonuje kod spod 0100h aż PC dojdzie na jego koniec; zwraca A.</summary>
    private static byte Run(Intel8085Cpu cpu, Ram bus, params byte[] code)
    {
        Array.Clear(bus.Memory, 0x100, 16);
        code.CopyTo(bus.Memory, 0x100);
        cpu.SetRegister("PC", 0x100);
        while (cpu.GetRegister("PC") != 0x100 + code.Length) cpu.Step();
        return (byte)cpu.GetRegister("A");
    }

    private static byte Rim(Intel8085Cpu cpu, Ram bus) => Run(cpu, bus, 0x20);

    private static void Sim(Intel8085Cpu cpu, Ram bus, int a) => Run(cpu, bus, 0x3E, (byte)a, 0x30); // MVI A,a; SIM

    /// <summary>Włącza IE (EI; NOP) i kończy na PC=0105h; maski zostają, chyba że podano inaczej (domyślnie odmaskowane wszystkie).</summary>
    private static void EnableInterrupts(Intel8085Cpu cpu, Ram bus, bool keepMasks = false)
    {
        if (keepMasks) Run(cpu, bus, 0xFB, 0x00, 0x00, 0x00, 0x00);
        else Run(cpu, bus, 0x3E, UnmaskAll, 0x30, 0xFB, 0x00); // MVI A,08; SIM; EI; NOP
    }

    private static int StepCode(Intel8085Cpu cpu, Ram bus, params byte[] code)
    {
        Array.Clear(bus.Memory, 0x100, 16);
        code.CopyTo(bus.Memory, 0x100);
        cpu.SetRegister("PC", 0x100);
        return cpu.Step().Cycles;
    }

    /// <summary>Wykonuje jeden krok, który ma być obsługą przerwania (12 lub 18 stanów T), i zwraca PC (wektor).</summary>
    private static long ServicedVector(Intel8085Cpu cpu)
    {
        var before = cpu.GetRegister("SP");
        var result = cpu.Step();
        Assert.True(result.Cycles >= 12, $"oczekiwano obsługi przerwania, cykle {result.Cycles}");
        Assert.Equal(before - 2, cpu.GetRegister("SP"));
        return cpu.GetRegister("PC");
    }

    private sealed class Ram : IBus
    {
        public byte[] Memory { get; } = new byte[0x10000];

        public byte Read(uint address) => Memory[address & 0xFFFF];

        public void Write(uint address, byte value) => Memory[address & 0xFFFF] = value;
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;

        public void Out(ushort port, byte value)
        {
        }
    }

    private sealed class DiffRam : IBus
    {
        public const int Size = 0x1000;

        public DiffRam(byte[] program) => program.CopyTo(Memory, 0);

        public byte[] Memory { get; } = new byte[Size];

        public byte Read(uint address) => Memory[address & (Size - 1)];

        // 20h i 30h (RIM/SIM) zapisane przez program zamieniane na NOP w obu pamięciach: 8085 wykonałby je inaczej niż 8080.
        public void Write(uint address, byte value) => Memory[address & (Size - 1)] = value is 0x20 or 0x30 ? (byte)0 : value;
    }

    private sealed class DiffPorts : IPortBus
    {
        public long Hash { get; private set; }

        public int Count { get; private set; }

        public byte In(ushort port) => (byte)(port * 31 + 7);

        public void Out(ushort port, byte value)
        {
            Hash = Hash * 1_000_003 + (port << 8 | value);
            Count++;
        }
    }
}
