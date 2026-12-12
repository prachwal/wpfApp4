using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

public sealed class PpuDebugCaptureTests
{
    private static Ppu2C02 Create()
    {
        NesCartridge cartridge = new(0, 0, new byte[16 * 1024], [], 0, 0, 8 * 1024, 0,
            NesMirroring.Horizontal, false, false, 0, 0);
        Ppu2C02 ppu = new(NesRegionTiming.Ntsc, NesMapperFactory.Create(cartridge));
        ppu.RunTo((long)NesRegionTiming.Ntsc.WarmupCpuCycles * NesRegionTiming.Ntsc.CpuDivisor + 100);
        return ppu;
    }

    private static void WriteVram(Ppu2C02 ppu, int address, params byte[] bytes)
    {
        ppu.WriteRegister(6, (byte)(address >> 8));
        ppu.WriteRegister(6, (byte)address);
        foreach (byte value in bytes)
        {
            ppu.WriteRegister(7, value);
        }
    }

    [Fact]
    public void Captures_ReturnPpuMemoryWithoutAdvancingThePpu()
    {
        Ppu2C02 ppu = Create();
        WriteVram(ppu, 0x0000, 0xA5, 0x5A);
        WriteVram(ppu, 0x2000, 0x13, 0x27);
        WriteVram(ppu, 0x3F00, 0x21, 0x16);
        ppu.WriteRegister(3, 0);
        ppu.WriteRegister(4, 0x84);
        long clock = ppu.Clock;
        int address = ppu.VramAddress;

        byte[] palette = ppu.CapturePalette();
        byte[] oam = ppu.CaptureOam();
        byte[] nametables = ppu.CaptureNametables();
        byte[] patterns = ppu.CapturePatterns();

        Assert.Equal(32, palette.Length);
        Assert.Equal(256, oam.Length);
        Assert.Equal(4096, nametables.Length);
        Assert.Equal(8192, patterns.Length);
        Assert.Equal((byte)0x21, palette[0]);
        Assert.Equal((byte)0x21, palette[16]);
        Assert.Equal((byte)0x84, oam[0]);
        Assert.Equal((byte)0x13, nametables[0]);
        Assert.Equal((byte)0x27, nametables[1]);
        Assert.Equal((byte)0xA5, patterns[0]);
        Assert.Equal((byte)0x5A, patterns[1]);
        Assert.Equal(clock, ppu.Clock);
        Assert.Equal(address, ppu.VramAddress);
    }
}
