using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaDeniseTests
{
    [Fact]
    public void OneBitplaneUsesMsbFirstPixelsAndRgb12Palette()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        chip[0x1000] = 0x80;
        denise.WriteRegister(0x100, 0x1000); denise.WriteRegister(0x180, 0); denise.WriteRegister(0x182, 0x0F00);
        denise.WriteRegister(0x0E0, 0); denise.WriteRegister(0x0E2, 0x1000);
        denise.RenderScanline(chip, 0);
        Assert.Equal(0xFFFF0000u, denise.Frame[0]);
        Assert.Equal(0xFFFF0000u, denise.Frame[1]); // a LoRes pixel is two frame pixels wide
        Assert.Equal(0xFF000000u, denise.Frame[2]);
        Assert.Equal(0x1028u, denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void HiResDrawsOneFramePixelPerBitAndFetches80BytesALine()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        chip[0x1000] = 0x80; chip[0x1000 + 79] = 0x01;
        denise.WriteRegister(0x100, 0x9000); denise.WriteRegister(0x182, 0x0F00);
        denise.WriteRegister(0x092, 0x3C); denise.WriteRegister(0x094, 0xD4); // HiRes needs the HiRes fetch window
        denise.WriteRegister(0x0E0, 0); denise.WriteRegister(0x0E2, 0x1000);
        denise.RenderScanline(chip, 0);
        Assert.Equal(0xFFFF0000u, denise.Frame[0]);
        Assert.Equal(0xFF000000u, denise.Frame[1]);
        Assert.Equal(0xFFFF0000u, denise.Frame[639]);
        Assert.Equal(0x1000u + 80, denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void DeniseSnapshotRestoresPalettePointersAndRenderedFrame()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        chip[0x2000] = 0x80;
        denise.WriteRegister(0x100, 0x1000); denise.WriteRegister(0x182, 0x00F0);
        denise.WriteRegister(0x0E0, 0); denise.WriteRegister(0x0E2, 0x2000); denise.RenderScanline(chip, 0);
        AmigaDeniseSnapshot snapshot = denise.Capture();
        denise.WriteRegister(0x182, 0x0F00); denise.RenderScanline(chip, 0);
        denise.Restore(snapshot);
        Assert.Equal(0xFF00FF00u, denise.Frame[0]);
        Assert.Equal(snapshot.BitplanePointers[0], denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void SixPlanesWithoutHomodOrDualPlayfieldAreExtraHalfBrightness()
    {
        // Six planes, no HOMOD, no DBLPF: index 37 is colour 5 at half brightness (see AmigaDenisePlayfieldTests for the rest).
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        for (int plane = 0; plane < 6; plane++)
        {
            denise.WriteRegister((ushort)(0x0E0 + plane * 4), 0);
            denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)(0x1000 + plane * 0x100));
            chip[0x1000 + plane * 0x100] = 0x80;
        }
        denise.WriteRegister(0x100, 0x6000);
        denise.WriteRegister(0x1BE, 0x0F00);

        denise.RenderScanline(chip, 0);

        Assert.Equal(0xFF770000u, denise.Frame[0]); // 0x0F00 halved: red 7
    }

    [Fact]
    public void SuperHiResOnAgaFetchesFourTimesLoResAndSamplesTwoToOne()
    {
        AmigaProfile a1200 = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m");
        AmigaMachine machine = AmigaMachine.Create(a1200, new byte[512 * 1024]);
        AmigaDenise denise = machine.Bus.Custom.Denise;
        byte[] chip = machine.Bus.ChipRam;
        chip[0x1000] = 0b1010_0000; // SHRES bits 7 and 5 set -> sampled output dots 0 and 1
        chip[0x1000 + 159] = 0b0000_0010; // near right edge of 160-byte SHRES line
        denise.WriteRegister(0x100, 0x1040); // 1 plane + SHRES (bit 6)
        denise.WriteRegister(0x180, 0x0000);
        denise.WriteRegister(0x182, 0x0F00);
        denise.WriteRegister(0x092, 0x3C);
        denise.WriteRegister(0x094, 0xD4);
        denise.WriteRegister(0x0E0, 0);
        denise.WriteRegister(0x0E2, 0x1000);

        denise.RenderScanline(chip, 0);

        Assert.Equal(0xFFFF0000u, denise.Frame[0]);
        Assert.Equal(0xFFFF0000u, denise.Frame[1]);
        Assert.Equal(0xFF000000u, denise.Frame[2]);
        Assert.Equal(0xFFFF0000u, denise.Frame[639]);
        Assert.Equal(0x1000u + 160, denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void DiwStopFollowedByDiwHighOnSameLineDoesNotCloseWindow()
    {
        AmigaProfile a1200 = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m");
        AmigaMachine machine = AmigaMachine.Create(a1200, new byte[512 * 1024]);
        AmigaDenise denise = machine.Bus.Custom.Denise;
        byte[] chip = machine.Bus.ChipRam;

        // Open vertical window at line $2C, stop at $1AC.
        denise.WriteRegister(0x08E, 0x2C81); // DIWSTRT
        denise.WriteRegister(0x090, 0xACC1); // DIWSTOP (V8=0 initially -> $AC)
        denise.WriteRegister(0x1E4, 0x2100); // DIWHIGH (V8=1 for stop -> $1AC)
        denise.WriteRegister(0x100, 0x1000);
        denise.WriteRegister(0x180, 0x0000);
        denise.WriteRegister(0x182, 0x0F00);
        denise.WriteRegister(0x0E0, 0);
        denise.WriteRegister(0x0E2, 0x1000);
        chip[0x1000] = 0x80;

        // Copper list at $0000: on line $AC, write DIWSTOP=$ACC1 followed immediately by DIWHIGH=$2100.
        static void PutWord(byte[] ram, int addr, ushort value)
        {
            ram[addr] = (byte)(value >> 8);
            ram[addr + 1] = (byte)value;
        }
        PutWord(chip, 0x00, 0xAC01); PutWord(chip, 0x02, 0xFFFE); // WAIT ($AC, $01)
        PutWord(chip, 0x04, 0x0090); PutWord(chip, 0x06, 0xACC1); // MOVE DIWSTOP
        PutWord(chip, 0x08, 0x01E4); PutWord(chip, 0x0A, 0x2100); // MOVE DIWHIGH (V8=1)
        PutWord(chip, 0x0C, 0xFFFF); PutWord(chip, 0x0E, 0xFFFE); // END

        machine.Bus.Custom.WriteRegister(0x096, 0x83C0); // DMAEN | BPLEN | COPEN
        machine.Bus.Custom.WriteRegister(0x080, 0x0000);
        machine.Bus.Custom.WriteRegister(0x082, 0x0000);
        machine.Bus.Custom.WriteRegister(0x088, 0x0000); // strobe COPJMP1

        // Run past line $AC (0xAD lines).
        machine.Clock.Advance((0xAD) * AmigaProfile.CpuCyclesPerLine * a1200.ClockMultiplier);

        Assert.True(denise.Capture().VerticalWindowOpen);
    }

    [Fact]
    public void CopperFmode3PointerReloadAfterLastBurstIsNotCorruptedByModulo()
    {
        AmigaProfile a1200 = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m");
        AmigaMachine machine = AmigaMachine.Create(a1200, new byte[512 * 1024]);
        AmigaDenise denise = machine.Bus.Custom.Denise;
        byte[] chip = machine.Bus.ChipRam;

        denise.WriteRegister(0x08E, 0x2C81);
        denise.WriteRegister(0x090, 0xF4C1);
        denise.WriteRegister(0x1FC, 0x0003); // FMODE = 64-bit (mult = 4)
        denise.WriteRegister(0x092, 0x0038); // DDFSTRT = $38
        denise.WriteRegister(0x094, 0x00B8); // DDFSTOP = $B8 -> last burst ends at $C0
        denise.WriteRegister(0x100, 0x1000); // 1 plane LoRes
        denise.WriteRegister(0x108, 0x0008); // BPL1MOD = +8
        denise.WriteRegister(0x0E0, 0);
        denise.WriteRegister(0x0E2, 0x1000);

        static void PutWord(byte[] ram, int addr, ushort value)
        {
            ram[addr] = (byte)(value >> 8);
            ram[addr + 1] = (byte)value;
        }
        // On line $40, wait until $C2 (after real last burst $C0, before old buggy $D8) and reload BPL1PT=$2000.
        PutWord(chip, 0x00, 0x40C3); PutWord(chip, 0x02, 0xFFFE); // WAIT ($40, $C2)
        PutWord(chip, 0x04, 0x00E0); PutWord(chip, 0x06, 0x0000); // MOVE BPL1PTH
        PutWord(chip, 0x08, 0x00E2); PutWord(chip, 0x0A, 0x2000); // MOVE BPL1PTL
        PutWord(chip, 0x0C, 0xFFFF); PutWord(chip, 0x0E, 0xFFFE); // END

        machine.Bus.Custom.WriteRegister(0x096, 0x83C0); // DMAEN | BPLEN | COPEN
        machine.Bus.Custom.WriteRegister(0x080, 0x0000);
        machine.Bus.Custom.WriteRegister(0x082, 0x0000);
        machine.Bus.Custom.WriteRegister(0x088, 0x0000); // strobe COPJMP1

        machine.Clock.Advance(0x41 * AmigaProfile.CpuCyclesPerLine * a1200.ClockMultiplier);

        // Pointer must remain $2000 (not corrupted by leftover advance + BPL1MOD=8).
        Assert.Equal(0x2000u, denise.Capture().BitplanePointers[0]);
    }
}
