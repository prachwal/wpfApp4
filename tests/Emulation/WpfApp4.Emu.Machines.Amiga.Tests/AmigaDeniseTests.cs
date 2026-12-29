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
}
