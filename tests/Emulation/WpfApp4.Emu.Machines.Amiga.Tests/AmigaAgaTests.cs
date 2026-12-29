using System.Text.Json;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaAgaTests
{
    private static AmigaBus CreateBus(AmigaChipset chipset)
    {
        byte[] rom = new byte[512 * 1024];
        var profile = new AmigaProfile($"amiga-{chipset}-test", $"Test_{chipset}", 0, 7_093_790, 2048 * 1024, chipset);
        var denise = new AmigaDenise();
        var custom = new AmigaCustomChips(denise);
        var ciaA = new AmigaCia8520();
        var ciaB = new AmigaCia8520();
        return new AmigaBus(rom, profile, custom, ciaA, ciaB);
    }

    [Theory]
    [InlineData(AmigaChipset.Ocs, 0x8000)]
    [InlineData(AmigaChipset.Ecs, 0xA000)]
    [InlineData(AmigaChipset.Aga, 0xA300)]
    public void VposrReportsExpectedChipsetIdWithLof(AmigaChipset chipset, ushort expected)
    {
        AmigaCustomChips custom = CreateBus(chipset).Custom;

        Assert.Equal(expected, custom.ReadRegister(0x004));
    }

    [Theory]
    [InlineData(AmigaChipset.Ocs, 0xFFFF)]
    [InlineData(AmigaChipset.Ecs, 0x00FC)]
    [InlineData(AmigaChipset.Aga, 0x00F8)]
    public void DeniseIdReportsExpectedChipsetId(AmigaChipset chipset, ushort expected)
    {
        AmigaCustomChips custom = CreateBus(chipset).Custom;

        Assert.Equal(expected, custom.ReadRegister(0x07C));
    }

    [Fact]
    public void AgaEnablesEcsBlitterAndBeamcon0()
    {
        AmigaCustomChips custom = CreateBus(AmigaChipset.Aga).Custom;

        Assert.True(custom.IsEcs);
        Assert.True(custom.IsAga);
        Assert.Equal((ushort)0x0020, custom.Beamcon0);

        custom.WriteRegister(0x1DC, 0x1B88);
        Assert.Equal((ushort)0x1B88, custom.Beamcon0);

        // Enable DMA master + blitter DMA
        custom.WriteRegister(AmigaCustomChips.DmaconOffset, 0x8240);
        // Write BLTCON0L ($05A), BLTDPT ($054/$056), BLTSIZV ($05C), BLTSIZH ($05E)
        custom.WriteRegister(0x05A, 0x00F0);
        custom.WriteRegister(0x054, 0x0000);
        custom.WriteRegister(0x056, 0x0100);
        custom.WriteRegister(0x05C, 2); // height = 2
        custom.WriteRegister(0x05E, 2); // width = 2 words (starts blit)

        Assert.True(custom.Blitter.Busy);
    }

    [Fact]
    public void BusPropagatesAgaChipsetFromProfile()
    {
        AmigaBus bus = CreateBus(AmigaChipset.Aga);

        Assert.Equal(AmigaChipset.Aga, bus.Custom.Chipset);
        Assert.True(bus.Custom.IsAga);
        Assert.True(bus.Custom.IsEcs);
        Assert.True(bus.Custom.Denise.Capture().IsAga);
        Assert.Equal((ushort)0x00F8, bus.Custom.ReadRegister(0x07C));
        Assert.Equal((ushort)0xA300, bus.Custom.ReadRegister(0x004));
    }

    [Fact]
    public void Bplcon3SelectsAllEightPaletteBanksAndSupportsLoct()
    {
        AmigaCustomChips custom = CreateBus(AmigaChipset.Aga).Custom;
        AmigaDenise denise = custom.Denise;
        Assert.Equal((ushort)0x0C00, denise.Bplcon3);

        // Bank 0, LOCT=0: nibble duplication (0xABC -> 0xFFAABBCC)
        denise.WriteRegister(0x106, 0x0000);
        denise.WriteRegister(0x180, 0x0ABC);
        // Bank 0, LOCT=1: fine-tune low nibbles without clobbering high nibbles
        denise.WriteRegister(0x106, 0x0200);
        denise.WriteRegister(0x180, 0x0123);

        // Write unique values into all 8 banks at reg 0 (color indices 0, 32, 64, ..., 224)
        for (int bank = 1; bank < 8; bank++)
        {
            denise.WriteRegister(0x106, (ushort)(bank << 13));
            denise.WriteRegister(0x180, (ushort)((bank << 8) | (bank << 4) | bank));
            denise.WriteRegister(0x106, (ushort)((bank << 13) | 0x0200));
            denise.WriteRegister(0x180, (ushort)(((bank + 1) << 8) | ((bank + 2) << 4) | (bank + 3)));
        }

        // Verify via snapshot AGA palette
        AmigaDeniseSnapshot snap = denise.Capture();
        Assert.NotNull(snap.AgaPalette);
        Assert.Equal(256, snap.AgaPalette.Length);
        Assert.Equal(0xFFA1_B2C3u, snap.AgaPalette[0]);
        Assert.Equal((ushort)0x0ABC, snap.Colors[0]); // bank 0 high-nibble legacy compatibility

        for (int bank = 1; bank < 8; bank++)
        {
            uint hi = (uint)bank;
            uint expected = 0xFF00_0000u
                | (((hi << 4) | (uint)(bank + 1)) << 16)
                | (((hi << 4) | (uint)(bank + 2)) << 8)
                | ((hi << 4) | (uint)(bank + 3));
            Assert.Equal(expected, snap.AgaPalette[bank * 32]);
        }

        // Re-writing with LOCT=0 replaces both high and low nibbles
        denise.WriteRegister(0x106, 0x0000);
        denise.WriteRegister(0x180, 0x0357);
        Assert.Equal(0xFF33_5577u, denise.Capture().AgaPalette![0]);
    }

    [Fact]
    public void BrdrblnkFillsBorderWithBlackInsteadOfColor0()
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;
        byte[] chipRam = new byte[512 * 1024];

        denise.WriteRegister(0x106, 0x0000);
        denise.WriteRegister(0x180, 0x0F00); // color 0 = red

        // With BRDRBLNK=0, border is color 0 (red)
        denise.RenderScanline(chipRam, 0, bitplaneDma: false);
        Assert.Equal(0xFFFF_0000u, denise.Frame[0]);

        // With BRDRBLNK=1 (bit 5 = 0x0020), border is opaque black
        denise.WriteRegister(0x106, 0x0020);
        denise.RenderScanline(chipRam, 0, bitplaneDma: false);
        Assert.Equal(0xFF00_0000u, denise.Frame[0]);
    }

    [Fact]
    public void KillEhbTogglesSixPlaneModeBetweenEhbAndBank1()
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;
        byte[] chipRam = new byte[512 * 1024];

        // Set color 0 (bank 0) = 0x084C -> 0xFF8844CC
        denise.WriteRegister(0x106, 0x0000);
        denise.WriteRegister(0x180, 0x084C);
        // Set color 32 (bank 1, reg 0) = 0x00F0 -> 0xFF00FF00
        denise.WriteRegister(0x106, 1 << 13);
        denise.WriteRegister(0x180, 0x00F0);

        // Put pixel value 32 (only plane 6 bit set) at the first pixel of every row byte
        const int plane6Addr = 0x1000;
        for (int i = 0; i < 40; i++) chipRam[plane6Addr + i] = 0xFF;

        denise.WriteRegister(0x0E0, 0x0000); denise.WriteRegister(0x0E2, 0x0000); // plane 1 = 0
        denise.WriteRegister(0x0E4, 0x0000); denise.WriteRegister(0x0E6, 0x0000); // plane 2 = 0
        denise.WriteRegister(0x0E8, 0x0000); denise.WriteRegister(0x0EA, 0x0000); // plane 3 = 0
        denise.WriteRegister(0x0EC, 0x0000); denise.WriteRegister(0x0EE, 0x0000); // plane 4 = 0
        denise.WriteRegister(0x0F0, 0x0000); denise.WriteRegister(0x0F2, 0x0000); // plane 5 = 0
        denise.WriteRegister(0x0F4, 0x0000); denise.WriteRegister(0x0F6, plane6Addr); // plane 6 = 0xFF

        denise.WriteRegister(0x100, 0x6200); // 6 planes, LoRes, COLOR

        // KILLEHB=0 -> EHB: color 32 is half-brightness of color 0 (0xFF442266)
        denise.WriteRegister(0x104, 0x0000);
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFF44_2266u, denise.Frame[0]);

        // KILLEHB=1 (BPLCON2 bit 9 = 0x0200) -> plain 6-plane reading bank 1 color 32 (0xFF00FF00)
        denise.WriteRegister(0x0F6, plane6Addr); // restore plane 6 pointer advanced by the previous scanline
        denise.WriteRegister(0x104, 0x0200);
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFF00_FF00u, denise.Frame[0]);
    }

    [Fact]
    public void CustomSnapshotRoundTripsAgaAndRestoresLegacyEcsAndOcs()
    {
        AmigaCustomChips aga = CreateBus(AmigaChipset.Aga).Custom;
        aga.WriteRegister(0x1DC, 0x00A0);
        AmigaCustomSnapshot snap = aga.Capture();

        Assert.Equal(AmigaChipset.Aga, snap.Chipset);
        Assert.True(snap.IsEcs);

        AmigaCustomChips restored = CreateBus(AmigaChipset.Ocs).Custom;
        restored.Restore(snap);
        Assert.Equal(AmigaChipset.Aga, restored.Chipset);
        Assert.True(restored.IsAga);
        Assert.True(restored.IsEcs);
        Assert.True(restored.Denise.Capture().IsAga);
        Assert.Equal((ushort)0x00F8, restored.ReadRegister(0x07C));
        Assert.Equal((ushort)0x00A0, restored.Beamcon0);

        // Legacy snapshot with Chipset == null and IsEcs == true -> Ecs
        AmigaCustomSnapshot legacyEcs = snap with { Chipset = null, IsEcs = true };
        restored.Restore(legacyEcs);
        Assert.Equal(AmigaChipset.Ecs, restored.Chipset);
        Assert.False(restored.IsAga);
        Assert.Equal((ushort)0x00FC, restored.ReadRegister(0x07C));

        // Legacy snapshot with Chipset == null and IsEcs == false -> Ocs
        AmigaCustomSnapshot legacyOcs = snap with { Chipset = null, IsEcs = false };
        restored.Restore(legacyOcs);
        Assert.Equal(AmigaChipset.Ocs, restored.Chipset);
        Assert.False(restored.IsEcs);
        Assert.Equal((ushort)0xFFFF, restored.ReadRegister(0x07C));
    }

    [Fact]
    public void DeniseSnapshotRoundTripsAgaPaletteAndRestoresLegacy()
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;

        denise.WriteRegister(0x106, (3 << 13)); // bank 3
        denise.WriteRegister(0x182, 0x0246);
        denise.WriteRegister(0x106, (3 << 13) | 0x0200); // bank 3, LOCT=1
        denise.WriteRegister(0x182, 0x0135);
        denise.WriteRegister(0x106, 0x0020); // BRDRBLNK

        AmigaDeniseSnapshot snap = denise.Capture();
        Assert.True(snap.IsAga);
        Assert.Equal((ushort)0x0020, snap.Bplcon3);
        Assert.NotNull(snap.AgaPalette);
        Assert.Equal(0xFF21_4365u, snap.AgaPalette[3 * 32 + 1]);

        var restored = new AmigaDenise();
        restored.Restore(snap);
        Assert.True(restored.Capture().IsAga);
        Assert.Equal((ushort)0x0020, restored.Bplcon3);
        Assert.Equal(0xFF21_4365u, restored.Capture().AgaPalette![3 * 32 + 1]);

        // Legacy JSON without AgaPalette / Bplcon3 / IsAga
        JsonObject json = JsonSerializer.SerializeToNode(snap)!.AsObject();
        json.Remove("AgaPalette");
        json.Remove("Bplcon3");
        json.Remove("IsAga");
        AmigaDeniseSnapshot legacy = JsonSerializer.Deserialize<AmigaDeniseSnapshot>(json.ToJsonString())!;

        var fromLegacy = new AmigaDenise();
        fromLegacy.Restore(legacy);
        Assert.False(fromLegacy.Capture().IsAga);
        Assert.Equal((ushort)0x0C00, fromLegacy.Bplcon3);
        Assert.Null(fromLegacy.Capture().AgaPalette);
    }

    private static void SetAgaColor(AmigaDenise denise, int index, uint argb)
    {
        int bank = (index >> 5) & 7;
        int reg = index & 31;
        uint rHi = (argb >> 20) & 0xF, gHi = (argb >> 12) & 0xF, bHi = (argb >> 4) & 0xF;
        uint rLo = (argb >> 16) & 0xF, gLo = (argb >> 8) & 0xF, bLo = argb & 0xF;
        denise.WriteRegister(0x106, (ushort)(bank << 13));
        denise.WriteRegister((ushort)(0x180 + reg * 2), (ushort)((rHi << 8) | (gHi << 4) | bHi));
        denise.WriteRegister(0x106, (ushort)((bank << 13) | 0x0200));
        denise.WriteRegister((ushort)(0x180 + reg * 2), (ushort)((rLo << 8) | (gLo << 4) | bLo));
    }

    private static void SetPlanePointer(AmigaDenise denise, int plane, uint address)
    {
        denise.WriteRegister((ushort)(0x0E0 + plane * 4), (ushort)(address >> 16));
        denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)(address & 0xFFFE));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EightBitplanesRenderFromBank6InLoResAndHiRes(bool hires)
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;
        byte[] chipRam = new byte[512 * 1024];

        // Color 192 (planes 7 & 8 = bits 6 & 7) = 0xFF12_3456
        SetAgaColor(denise, 192, 0xFF12_3456u);
        for (int p = 0; p < 6; p++) SetPlanePointer(denise, p, 0x0800);
        SetPlanePointer(denise, 6, 0x1000);
        SetPlanePointer(denise, 7, 0x1100);
        Array.Fill(chipRam, (byte)0xFF, 0x1000, 80);
        Array.Fill(chipRam, (byte)0xFF, 0x1100, 80);

        ushort bplcon0 = (ushort)((hires ? 0x8000 : 0x0000) | 0x0010 | 0x0200); // BPU3=1, BPU2..0=0 -> 8 planes
        denise.WriteRegister(0x100, bplcon0);
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);

        Assert.Equal(0xFF12_3456u, denise.Frame[0]);
        Assert.Equal(0xFF12_3456u, denise.Frame[320]);
    }

    [Fact]
    public void OcsIgnoresBpu3AndPlanes7And8()
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Ocs).Custom.Denise;
        byte[] chipRam = new byte[512 * 1024];

        denise.WriteRegister(0x180, 0x0F00); // color 0 = red
        SetPlanePointer(denise, 6, 0x1000);
        SetPlanePointer(denise, 7, 0x1100);
        Array.Fill(chipRam, (byte)0xFF, 0x1000, 80);

        denise.WriteRegister(0x100, 0x0010 | 0x0200); // BPU3=1, BPU2..0=0 -> 0 planes on OCS
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);

        Assert.Equal(0xFFFF_0000u, denise.Frame[0]);
        Assert.Null(denise.Capture().ExtraBitplanePointers);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ham8HoldsAndModifiesSixBitChannelsInLoResAndHiRes(bool hires)
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;
        byte[] chipRam = new byte[512 * 1024];

        // Pixel 0: ctrl=00, data=1 -> base color 1 = 0xFF_11_22_33 (note LSBs: R=1, G=2, B=3 -> binary ..01, ..10, ..11)
        // Pixel 1: ctrl=01 (Blue), data=0x2A -> B = (0x2A << 2) | 3 = 0xAB
        // Pixel 2: ctrl=10 (Red), data=0x30 -> R = (0x30 << 2) | 1 = 0xC1
        // Pixel 3: ctrl=11 (Green), data=0x14 -> G = (0x14 << 2) | 2 = 0x52
        byte[] values = [0x01, (byte)(0x40 | 0x2A), (byte)(0x80 | 0x30), (byte)(0xC0 | 0x14)];
        SetAgaColor(denise, 1, 0xFF11_2233u);

        for (int p = 0; p < 8; p++)
        {
            uint addr = (uint)(0x1000 + p * 0x100);
            SetPlanePointer(denise, p, addr);
            byte b = 0;
            for (int x = 0; x < 4; x++)
                if (((values[x] >> p) & 1) != 0) b |= (byte)(1 << (7 - x));
            chipRam[addr] = b;
        }

        ushort bplcon0 = (ushort)((hires ? 0x8000 : 0x0000) | 0x0800 | 0x0010 | 0x0200); // HAM8
        denise.WriteRegister(0x100, bplcon0);
        if (hires) { denise.WriteRegister(0x092, 0x3C); denise.WriteRegister(0x094, 0xD4); }
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);

        int unit = hires ? 1 : 2;
        Assert.Equal(0xFF11_2233u, denise.Frame[0 * unit]);
        Assert.Equal(0xFF11_22ABu, denise.Frame[1 * unit]);
        Assert.Equal(0xFFC1_22ABu, denise.Frame[2 * unit]);
        Assert.Equal(0xFFC1_52ABu, denise.Frame[3 * unit]);
    }

    [Fact]
    public void EightPlaneDualPlayfieldUsesPf2OffsetAndPriority()
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;
        byte[] chipRam = new byte[512 * 1024];

        // PF1 = 9 (planes 1 & 7 -> bits 0 and 6)
        // PF2 = 10 (planes 4 & 8 -> bits 3 and 7)
        // With PF2OF = 5 -> offset = 32, PF2 color index = 32 + 10 = 42.
        SetAgaColor(denise, 9, 0xFFAA_0000u);
        SetAgaColor(denise, 42, 0xFF00_00BBu);
        denise.WriteRegister(0x106, 5 << 10); // PF2OF = 5 (offset 32)

        for (int p = 0; p < 8; p++)
        {
            uint addr = (uint)(0x1000 + p * 0x100);
            SetPlanePointer(denise, p, addr);
            if (p is 0 or 6 or 3 or 7) Array.Fill(chipRam, (byte)0xFF, (int)addr, 40);
        }

        denise.WriteRegister(0x100, 0x0400 | 0x0010 | 0x0200); // DBLPF + 8 planes
        // PF1 in front
        denise.WriteRegister(0x104, 0x0000);
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFFAA_0000u, denise.Frame[0]);

        // PF2 in front (bit 6 = 0x0040)
        for (int p = 0; p < 8; p++) SetPlanePointer(denise, p, (uint)(0x1000 + p * 0x100));
        denise.WriteRegister(0x104, 0x0040);
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFF00_00BBu, denise.Frame[0]);
    }

    [Fact]
    public void Bplcon4AppliesBplamXorAndSpriteBankOffsets()
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;
        byte[] chipRam = new byte[512 * 1024];

        // Plain pixel index 1 XOR BPLAM 0x20 -> color 0x21 (33)
        SetAgaColor(denise, 0x21, 0xFF11_CC33u);
        SetPlanePointer(denise, 0, 0x1000);
        Array.Fill(chipRam, (byte)0xFF, 0x1000, 40);
        denise.WriteRegister(0x100, 0x1200);
        denise.WriteRegister(0x10C, 0x2011); // BPLAM=0x20, ESPRM=1, OSPRM=1
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFF11_CC33u, denise.Frame[0]);

        // Sprite 0 (even) with ESPRM=2 -> bank 0x20, color 0x20 + 1 = 0x21
        // Sprite 1 (odd) with OSPRM=3 -> bank 0x30, color 0x30 + 1 = 0x31
        SetAgaColor(denise, 0x21, 0xFFEE_1122u);
        SetAgaColor(denise, 0x31, 0xFF22_33EEu);
        denise.WriteRegister(0x10C, 0x0023); // ESPRM=2, OSPRM=3
        denise.WriteRegister(0x104, 0x003F); // sprites in front of playfield

        // Sprite 0 at HSTART $80 (dot 0)
        denise.WriteRegister(0x140, (0x2C << 8) | 0x40);
        denise.WriteRegister(0x142, 0x0000);
        denise.WriteRegister(0x146, 0x0000);
        denise.WriteRegister(0x144, 0x8000);

        // Sprite 1 at HSTART $90 (dot 32)
        denise.WriteRegister(0x148, (0x2C << 8) | 0x48);
        denise.WriteRegister(0x14A, 0x0000);
        denise.WriteRegister(0x14E, 0x0000);
        denise.WriteRegister(0x14C, 0x8000);

        SetPlanePointer(denise, 0, 0x1000);
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFFEE_1122u, denise.Frame[0]);
        Assert.Equal(0xFF22_33EEu, denise.Frame[32]);
    }

    [Fact]
    public void FmodeReducesBitplaneDmaSlotsAndSupports32And64PixelSprites()
    {
        byte[] rom = new byte[512 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        var profile = new AmigaProfile("amiga-aga-test", "Test_Aga", 0, 7_093_790, 2048 * 1024, AmigaChipset.Aga);
        AmigaMachine machine = AmigaMachine.Create(profile, rom);
        machine.Reset();
        AmigaCustomChips custom = machine.Bus.Custom;
        AmigaDenise denise = custom.Denise;
        byte[] chipRam = machine.Bus.ChipRam;

        custom.WriteRegister(AmigaCustomChips.DmaconOffset, 0x8300); // DMAEN | BPLEN
        denise.WriteRegister(0x100, 0x0010 | 0x0200); // 8 planes LoRes

        denise.WriteRegister(0x1FC, 0x0000); // 16-bit fetch
        machine.Clock.Advance(100 * AmigaProfile.CpuCyclesPerLine);
        int slots16 = custom.LastLineBitplaneDmaSlots;

        denise.WriteRegister(0x1FC, 0x0001); // 32-bit fetch
        machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
        int slots32 = custom.LastLineBitplaneDmaSlots;

        denise.WriteRegister(0x1FC, 0x0003); // 64-bit fetch
        machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
        int slots64 = custom.LastLineBitplaneDmaSlots;

        Assert.Equal(160, slots16); // 8 * 20 (DDFSTRT=$38, DDFSTOP=$D0, step=8)
        Assert.Equal(88, slots32);  // 8 * 11 (DDFSTRT=$38, DDFSTOP=$D0, step=16)
        Assert.Equal(48, slots64);  // 8 * 6  (DDFSTRT=$38, DDFSTOP=$D0, step=32)

        // Cuzco (Oxygene 1994): LoRes DDFSTRT=$38, DDFSTOP=$A0, FMODE=3 -> 5 bursts * 4 words = 20 words (40 B)
        denise.WriteRegister(0x092, 0x0038);
        denise.WriteRegister(0x094, 0x00A0);
        denise.WriteRegister(0x1FC, 0x0003);
        machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
        Assert.Equal(40, custom.LastLineBitplaneDmaSlots); // 8 planes * 5 bursts
        // HiRes 7-plane scene: DDFSTRT=$2C, DDFSTOP=$B4, FMODE=3 -> 10 bursts * 4 words = 40 words (80 B)
        denise.WriteRegister(0x092, 0x002C);
        denise.WriteRegister(0x094, 0x00B4);
        denise.WriteRegister(0x100, 0xF200); // HiRes, 7 planes
        machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
        Assert.Equal(70, custom.LastLineBitplaneDmaSlots); // 7 planes * 10 bursts

        // 64px sprite DMA (FMODE bits 3..2 = 11 -> 0x000C)
        denise.Reset();
        denise.WriteRegister(0x1FC, 0x000C); // 64px sprites
        denise.WriteRegister(0x104, 0x003F);
        SetAgaColor(denise, 17, 0xFF00_FFAAu); // sprite 0 value 1

        // Build 64px sprite control structure at 0x2000 (stride 16: POS at +0, CTL at +8)
        // VSTART = 44 ($2C), VSTOP = 46 ($2E), HSTART = $80
        chipRam[0x2000] = 0x2C; chipRam[0x2001] = 0x40;
        chipRam[0x2008] = 0x2E; chipRam[0x2009] = 0x00;
        // Line 0 dataA (64 bits at 0x2010): MSB and LSB set (pixel 0 and pixel 63)
        chipRam[0x2010] = 0x80;
        chipRam[0x2017] = 0x01;
        denise.WriteRegister(0x120, 0x0000);
        denise.WriteRegister(0x122, 0x2000);

        // Start sprite list at beam line 25 (row -19), then render beam 44 (row 0)
        denise.RenderScanline(chipRam, 25 - AmigaProfile.FirstVisibleLine, bitplaneDma: false, spriteDma: true);
        denise.RenderScanline(chipRam, 44 - AmigaProfile.FirstVisibleLine, bitplaneDma: false, spriteDma: true);

        // Pixel 0 is dots 0..1; pixel 63 is dots 126..127
        Assert.Equal(0xFF00_FFAAu, denise.Frame[0]);
        Assert.Equal(0xFF00_FFAAu, denise.Frame[126]);
        Assert.Equal(0xFF00_0000u, denise.Frame[128]);
    }

    [Fact]
    public void Bplcon3Spres2DrawsHiResSprites()
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;
        byte[] chipRam = new byte[512 * 1024];

        SetAgaColor(denise, 17, 0xFFFF_AA00u);
        denise.WriteRegister(0x106, 2 << 6); // SPRES = 2 (HiRes sprites)
        denise.WriteRegister(0x104, 0x003F);
        denise.WriteRegister(0x140, (0x2C << 8) | 0x40); // HSTART $80 -> dot 0
        denise.WriteRegister(0x142, 0x0000);
        denise.WriteRegister(0x146, 0x0000);
        denise.WriteRegister(0x144, 0x8000); // pixel 0 only

        denise.RenderScanline(chipRam, 0, bitplaneDma: false);

        Assert.Equal(0xFFFF_AA00u, denise.Frame[0]);
        Assert.Equal(0xFF00_0000u, denise.Frame[1]); // 1 dot wide, not 2
    }

    [Fact]
    public void DiwHighExtendsWindowAndResetsValidityOnStrtAndStopWrites()
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;
        byte[] chipRam = new byte[512 * 1024];

        SetAgaColor(denise, 0, 0xFF00_0000u);
        SetAgaColor(denise, 1, 0xFF00_FF00u);
        SetPlanePointer(denise, 0, 0x1000);
        Array.Fill(chipRam, (byte)0xFF, 0x1000, 40);
        denise.WriteRegister(0x100, 0x1200);

        // Set HSTART = $81 + 10 = $8B, HSTOP = $81 + 20 = $95 (H8 = 0 for both via DIWHIGH)
        denise.WriteRegister(0x08E, 0x2C8B);
        denise.WriteRegister(0x090, 0x2C95);
        denise.WriteRegister(0x1E4, 0x0100); // VStop8=1, HStart8=0, HStop8=0 -> right edge is dot (0x95 - 0x81) * 2 = 40
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);

        Assert.Equal(0xFF00_0000u, denise.Frame[18]);
        Assert.Equal(0xFF00_FF00u, denise.Frame[20]);
        Assert.Equal(0xFF00_0000u, denise.Frame[40]);

        // Writing $090 clears stop valid, so HStop defaults back to bit 8 = 1 (0x195)
        SetPlanePointer(denise, 0, 0x1000);
        denise.WriteRegister(0x090, 0x2C95);
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFF00_FF00u, denise.Frame[40]);
    }

    [Fact]
    public void Clxcon2FiltersSpriteCollisionsOnPlanes7And8()
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;
        byte[] chipRam = new byte[512 * 1024];

        // Plane 7 = 0 (all chipRam zero), enable plane 7 with match = 1 -> no collision
        denise.WriteRegister(0x100, 0x0010 | 0x0200); // 8 planes
        denise.WriteRegister(0x098, 0x0000); // CLXCON: planes 1..6 disabled
        denise.WriteRegister(0x10E, 0x0041); // CLXCON2: ENBP7=1, MVBP7=1
        denise.WriteRegister(0x140, (0x2C << 8) | 0x40);
        denise.WriteRegister(0x142, 0x0000);
        denise.WriteRegister(0x146, 0x0000);
        denise.WriteRegister(0x144, 0x8000);

        denise.RenderScanline(chipRam, 0, bitplaneDma: true);
        ushort clxMiss = denise.ReadClxdat();
        Assert.Equal(0, clxMiss & 0x0002); // sprite 0/1 vs odd planes

        // Match plane 7 = 0 -> collision hit
        denise.WriteRegister(0x10E, 0x0040); // ENBP7=1, MVBP7=0
        denise.RenderScanline(chipRam, 0, bitplaneDma: true);
        ushort clxHit = denise.ReadClxdat();
        Assert.NotEqual(0, clxHit & 0x0002);
    }

    [Fact]
    public void CopperSupports2MibPointersAndMidLineBplcon3ColorChanges()
    {
        byte[] rom = new byte[512 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        var profile = new AmigaProfile("amiga-aga-test", "Test_Aga", 0, 7_093_790, 2048 * 1024, AmigaChipset.Aga);
        AmigaMachine machine = AmigaMachine.Create(profile, rom);
        machine.Reset();
        AmigaCustomChips custom = machine.Bus.Custom;
        byte[] chipRam = machine.Bus.ChipRam;

        // COP1LC accepts up to bit 20 (2 MiB Chip RAM)
        custom.WriteRegister(0x080, 0x001F);
        custom.WriteRegister(0x082, 0x1000);
        Assert.Equal(0x001F_1000u, custom.Copper.Capture().List1);

        // Place Copper list at 0x180000 (above 512 KiB ECS/OCS limit)
        const int listAddr = 0x180000;
        static void Emit(byte[] ram, ref int at, ushort a, ushort b)
        {
            ram[at++] = (byte)(a >> 8); ram[at++] = (byte)a;
            ram[at++] = (byte)(b >> 8); ram[at++] = (byte)b;
        }
        int at = listAddr;
        Emit(chipRam, ref at, 0x0106, 0x0000); // BPLCON3 bank 0, LOCT=0
        Emit(chipRam, ref at, 0x0180, 0x0F00); // COLOR00 = red
        Emit(chipRam, ref at, 0x2C71, 0xFFFE); // wait mid-line on line $2C
        Emit(chipRam, ref at, 0x0106, 0x0200); // BPLCON3 bank 0, LOCT=1
        Emit(chipRam, ref at, 0x0180, 0x000F); // fine-tune blue low nibble
        Emit(chipRam, ref at, 0xFFFF, 0xFFFE);

        custom.WriteRegister(0x080, (ushort)(listAddr >> 16));
        custom.WriteRegister(0x082, (ushort)(listAddr & 0xFFFF));
        custom.WriteRegister(0x088, 0);
        custom.WriteRegister(AmigaCustomChips.DmaconOffset, 0x8280); // DMAEN | COPEN

        machine.Clock.Advance(AmigaProfile.FrameCycles);

        Assert.Equal(0xFFFF_0000u, custom.Denise.Frame[0]);
        Assert.Equal(0xFFF0_000Fu, custom.Denise.Frame[AmigaProfile.Width - 1]);
    }

    [Fact]
    public void DeniseAndSpriteSnapshotsRoundTripPhase3Fields()
    {
        AmigaDenise denise = CreateBus(AmigaChipset.Aga).Custom.Denise;

        SetPlanePointer(denise, 6, 0x12340);
        SetPlanePointer(denise, 7, 0x15678);
        denise.WriteRegister(0x10C, 0x5A23);
        denise.WriteRegister(0x1FC, 0x000F);
        denise.WriteRegister(0x1E4, 0x2123);
        denise.WriteRegister(0x10E, 0x00C2);

        AmigaDeniseSnapshot snap = denise.Capture();
        Assert.NotNull(snap.ExtraBitplanePointers);
        Assert.Equal([0x12340u, 0x15678u], snap.ExtraBitplanePointers);
        Assert.Equal((ushort)0x5A23, snap.Bplcon4);
        Assert.Equal((ushort)0x000F, snap.Fmode);
        Assert.Equal((ushort)0x2123, snap.DiwHigh);
        Assert.Equal((ushort)0x00C2, snap.Clxcon2);
        Assert.NotNull(snap.Sprites?.DataA64);
        Assert.NotNull(snap.Sprites?.DataB64);

        var restored = new AmigaDenise();
        restored.Restore(snap);
        AmigaDeniseSnapshot reCaptured = restored.Capture();
        Assert.NotNull(reCaptured.ExtraBitplanePointers);
        Assert.Equal([0x12340u, 0x15678u], reCaptured.ExtraBitplanePointers);
        Assert.Equal((ushort)0x5A23, reCaptured.Bplcon4);
        Assert.Equal((ushort)0x000F, reCaptured.Fmode);
        Assert.Equal((ushort)0x2123, reCaptured.DiwHigh);
        Assert.Equal((ushort)0x00C2, reCaptured.Clxcon2);
    }

    [Fact]
    public void A1200ProfileUses68ec020AndScalesClockAndPaulaAtTwoXRatio()
    {
        AmigaProfile profile = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m");
        Assert.Equal(M68kCpuModel.Mc68ec020, profile.CpuModel);
        Assert.Equal(2, profile.ClockMultiplier);
        Assert.Equal(AmigaProfile.FrameCycles * 2, profile.ProfileFrameCycles);
        Assert.InRange(profile.FramesPerSecond, 50.0, 50.2);
        Assert.True(profile.HasIde);
        Assert.True(profile.HasPcmcia);
        Assert.Equal(2048 * 1024, profile.ChipRamSize);
        Assert.True(profile.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.None));
        Assert.True(profile.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.RtcOnly));
        Assert.True(profile.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Fast4MWithRtc));
        Assert.True(profile.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Fast8MWithRtc));
        Assert.False(profile.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Slow512K));
        Assert.False(profile.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Chip1M));

        byte[] rom = new byte[512 * 1024];
        // Initial SSP = $0007FFFC, Initial PC = $00F80100
        rom[1] = 0x07; rom[2] = 0xFF; rom[3] = 0xFC;
        rom[5] = 0xF8; rom[6] = 0x01; rom[7] = 0x00;
        int pc = 0x100;
        // MOVEQ #-5, D0 ($70FB)
        rom[pc++] = 0x70; rom[pc++] = 0xFB;
        // EXTB.L D0 ($49C0) -> D0 = 0xFFFF_FFFB
        rom[pc++] = 0x49; rom[pc++] = 0xC0;
        // MOVEA.L #$0010_0000, A0 ($207C 0010 0000)
        rom[pc++] = 0x20; rom[pc++] = 0x7C; rom[pc++] = 0x00; rom[pc++] = 0x10; rom[pc++] = 0x00; rom[pc++] = 0x00;
        // MOVEC A0, VBR ($4E7B 8801)
        rom[pc++] = 0x4E; rom[pc++] = 0x7B; rom[pc++] = 0x88; rom[pc++] = 0x01;
        // BRA.S -2 ($60FE)
        rom[pc++] = 0x60; rom[pc] = 0xFE;

        AmigaMachine machine = AmigaMachine.Create(profile, rom);
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        Assert.Equal(M68kCpuModel.Mc68ec020, cpu.Model);

        // Execute MOVEQ, EXTB.L, MOVEA.L, MOVEC
        for (int i = 0; i < 4; i++) machine.Machine.RunInstruction();
        Assert.Equal(0xFFFF_FFFBu, (uint)cpu.GetRegister("D0"));
        Assert.Equal(0x0010_0000u, (uint)cpu.GetRegister("VBR"));

        // Reset clock and Paula, then advance exactly one A1200 frame (2x chipset cycles)
        machine.Clock.Reset();
        machine.Bus.Custom.Paula.Reset();
        machine.Clock.Advance(profile.ProfileFrameCycles);
        Assert.Equal(1, machine.Clock.TotalFrames);
        Assert.Equal(0, machine.Clock.Line);
        Assert.Equal(0, machine.Clock.ChipCycleRemainder);

        // Advance with odd cycle count to verify remainder carryover across calls
        machine.Clock.Advance(1);
        Assert.Equal(0, machine.Clock.LineCycleRemainder);
        Assert.Equal(1, machine.Clock.ChipCycleRemainder);
        machine.Clock.Advance(1);
        Assert.Equal(1, machine.Clock.LineCycleRemainder);
        Assert.Equal(0, machine.Clock.ChipCycleRemainder);

        // Paula audio should emit ~880 stereo frames (44100 / 50.08 Hz) for one A1200 frame
        machine.Bus.Custom.Paula.Advance(profile.ProfileFrameCycles);
        short[] audio = new short[4096];
        int frames = machine.Bus.Custom.Paula.ReadStereoSamples(audio);
        Assert.InRange(frames, 875, 885);

        // Snapshot round-trip preserves ChipCycleRemainder
        machine.Clock.Advance(1);
        AmigaMachineSnapshot snap = machine.Capture();
        Assert.Equal(1, snap.ChipCycleRemainder);
        AmigaMachine restored = AmigaMachine.Create(profile, rom);
        restored.Restore(snap);
        Assert.Equal(1, restored.Clock.ChipCycleRemainder);
    }

    [Fact]
    public void A1200GayleSharesIntReqAndIntEnaBetweenIdeAndPcmcia()
    {
        AmigaProfile profile = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m");
        byte[] rom = new byte[512 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMemoryConfiguration config = new(AmigaTrapdoorModule.None, AmigaZorroFastRamSize.None, AmigaPcmciaCard.Sram1M);
        AmigaMachine machine = AmigaMachine.Create(profile, rom, config);
        AmigaBus bus = machine.Bus;
        AmigaGayleIde ide = bus.GayleIde!;
        AmigaPcmciaSlot pcmcia = bus.Pcmcia!;

        ide.Disk.AttachImage(new byte[AmigaHardDisk.SectorBytes * 64]);

        // Enable both IDE (bit 7) and PCMCIA card IRQ (bit 3 / 0x08) via shared $DAA000 (GAYLE_INTENA).
        bus.WriteByte(AmigaGayleIde.IdeStart + 0xA000, 0x88, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x88, bus.ReadByte(AmigaGayleIde.IdeStart + 0xA000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x80, ide.GayleIntEna & 0x80);
        Assert.Equal(0x08, pcmcia.IntEna);

        // Raise IDE IRQ via canonical $DA201E (IDENTIFY DEVICE).
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x201A, 0xA0, M68kFunctionCode.SupervisorData);
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x201E, 0xEC, M68kFunctionCode.SupervisorData);
        Assert.True(ide.IdeIrqPending);
        Assert.Equal(0x80, bus.ReadByte(AmigaGayleIde.IdeStart + 0x9000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x80, bus.ReadByte(AmigaGayleIde.IdeStart + 0x8000, M68kFunctionCode.SupervisorData) & 0x80);
        Assert.NotEqual(0, bus.Custom.ReadRegister(0x01E) & (1 << 3));

        // Also raise PCMCIA IRQ bit 3 -> both bits visible in $DA9000.
        pcmcia.RaiseCardIrq(0x08);
        Assert.Equal(0x88, bus.ReadByte(AmigaGayleIde.IdeStart + 0x9000, M68kFunctionCode.SupervisorData));

        // Clear only IDE bit 7 (write 0x7F to $DA9000) -> PCMCIA IRQ remains asserted on INTREQ bit 3.
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x9000, 0x7F, M68kFunctionCode.SupervisorData);
        Assert.False(ide.IdeIrqPending);
        Assert.True(pcmcia.IrqAsserted);
        Assert.Equal(0x08, bus.ReadByte(AmigaGayleIde.IdeStart + 0x9000, M68kFunctionCode.SupervisorData));
        Assert.NotEqual(0, bus.Custom.ReadRegister(0x01E) & (1 << 3));

        // Write PCMCIA Reset space ($A40000) -> clears card IRQ bits 5..2, releasing INTREQ bit 3.
        bus.WriteByte(AmigaPcmciaSlot.ResetSpaceStart, 0x00, M68kFunctionCode.SupervisorData);
        Assert.False(pcmcia.IrqAsserted);
        Assert.Equal(0x00, bus.ReadByte(AmigaGayleIde.IdeStart + 0x9000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0, bus.Custom.ReadRegister(0x01E) & (1 << 3));
    }

    [Fact]
    public void AgaCpuUsesFreeOddSlotsWhenCopperSaturatesEvenSlots()
    {
        static long MeasureStallDuringCopperBurst(string profileId)
        {
            AmigaProfile profile = AmigaProfile.All.First(p => p.Id == profileId);
            byte[] rom = new byte[profile.Id.StartsWith("a1200", StringComparison.Ordinal) ? 512 * 1024 : 256 * 1024];
            rom[0] = 0x00; rom[1] = 0x00; rom[2] = 0x10; rom[3] = 0x00; // SSP
            rom[4] = 0x00; rom[5] = 0xF8; rom[6] = 0x00; rom[7] = 0x10; // PC
            AmigaMachine machine = AmigaMachine.Create(profile, rom);
            AmigaBus bus = machine.Bus;

            // Build a Copper list of 120 back-to-back MOVEs to COLOR01 ($0182) at $002000 so Copper saturates all 114 even slots.
            for (int i = 0; i < 120; i++)
            {
                int off = 0x2000 + i * 4;
                bus.ChipRam[off] = 0x01; bus.ChipRam[off + 1] = 0x82;
                bus.ChipRam[off + 2] = 0x00; bus.ChipRam[off + 3] = 0x00;
            }
            int endOff = 0x2000 + 120 * 4;
            bus.ChipRam[endOff] = 0xFF; bus.ChipRam[endOff + 1] = 0xFF;
            bus.ChipRam[endOff + 2] = 0xFF; bus.ChipRam[endOff + 3] = 0xFE;

            bus.Custom.WriteRegister(0x096, 0x8280); // DMAEN + COPEN
            bus.Custom.WriteRegister(0x080, 0x0000);
            bus.Custom.WriteRegister(0x082, 0x2000);
            bus.Custom.WriteRegister(0x088, 0x0000); // COPJMP1

            // Disable Kickstart ROM overlay (OVL=0) so $000100 reads Chip RAM instead of ROM.
            bus.CiaA.WriteRegister(2, 0x01);
            bus.CiaA.WriteRegister(0, 0x00);

            // Advance one full scanline + 64 cycles (past the $01..$07 refresh slots) so DrawLine + AccountScanlineDma runs.
            int lineCycles = AmigaProfile.CpuCyclesPerLine * Math.Max(1, (int)Math.Round(profile.CpuClockHz / 7_093_790.0));
            machine.Clock.Advance(lineCycles + 64);
            Assert.True(bus.Custom.LastLineCopperDmaSlots >= 112, $"Expected saturated Copper line, got {bus.Custom.LastLineCopperDmaSlots} slots.");
            _ = bus.TakeStallCycles(12); // clear any prior access count

            // Perform a single Chip RAM word read and measure CPU stall cycles.
            _ = bus.ReadWordBigEndian(0x000100, M68kFunctionCode.SupervisorData);
            return bus.TakeStallCycles(12);
        }

        long ocsStall = MeasureStallDuringCopperBurst("a500-pal-512k");
        long agaStall = MeasureStallDuringCopperBurst("a1200-pal-2m");

        Assert.True(ocsStall >= 400, $"OCS 68000 should stall when Copper saturates all even slots, got {ocsStall}.");
        Assert.InRange(agaStall, 0, 8);
    }

    [Fact]
    public void AgaHiresFmode3FetchWindowAlignsAtDisplayStart()
    {
        byte[] chipRam = new byte[512 * 1024];
        // Mark pixel 0 (bit 7 of byte 0) and pixel 639 (bit 0 of byte 79) in plane 0.
        chipRam[0x1000] = 0x80;
        chipRam[0x1000 + 79] = 0x01;

        // 1. Workbench 3.1: FMODE=3, BPLCON0=$A302, DDF=$38..$D8, DIW=$2C81..$2CC1, DIWHIGH=$2100, MOD=+72, BPLCON1=0.
        AmigaDenise wb = CreateBus(AmigaChipset.Aga).Custom.Denise;
        SetAgaColor(wb, 1, 0xFFFF_FFFFu);
        SetPlanePointer(wb, 0, 0x1000);
        wb.WriteRegister(0x1FC, 0x0003); // FMODE = 4x
        wb.WriteRegister(0x08E, 0x2C81); // DIWSTRT
        wb.WriteRegister(0x090, 0x2CC1); // DIWSTOP
        wb.WriteRegister(0x1E4, 0x2100); // DIWHIGH
        wb.WriteRegister(0x092, 0x0038); // DDFSTRT
        wb.WriteRegister(0x094, 0x00D8); // DDFSTOP
        wb.WriteRegister(0x108, 72);     // BPL1MOD = +72
        wb.WriteRegister(0x10A, 72);     // BPL2MOD = +72
        wb.WriteRegister(0x102, 0x0000); // BPLCON1 = 0
        wb.WriteRegister(0x100, 0xA302); // HiRes, 2 bitplanes
        wb.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFFFF_FFFFu, wb.Frame[0]);
        Assert.Equal(0xFF00_0000u, wb.Frame[1]);
        Assert.Equal(0xFF00_0000u, wb.Frame[638]);
        Assert.Equal(0xFFFF_FFFFu, wb.Frame[639]);

        // 2. Cuzco: FMODE=3, BPLCON0=$F200, DDF=$2C..$B4, DIW=$2981..$29C1, MOD=0, BPLCON1=0.
        AmigaDenise cuzco = CreateBus(AmigaChipset.Aga).Custom.Denise;
        SetAgaColor(cuzco, 1, 0xFFFF_FFFFu);
        SetPlanePointer(cuzco, 0, 0x1000);
        cuzco.WriteRegister(0x1FC, 0x0003); // FMODE = 4x
        cuzco.WriteRegister(0x08E, 0x2981); // DIWSTRT
        cuzco.WriteRegister(0x090, 0x29C1); // DIWSTOP
        cuzco.WriteRegister(0x092, 0x002C); // DDFSTRT
        cuzco.WriteRegister(0x094, 0x00B4); // DDFSTOP
        cuzco.WriteRegister(0x108, 0);      // BPL1MOD = 0
        cuzco.WriteRegister(0x10A, 0);      // BPL2MOD = 0
        cuzco.WriteRegister(0x102, 0x0000); // BPLCON1 = 0
        cuzco.WriteRegister(0x100, 0xF200); // HiRes, 7 bitplanes
        cuzco.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFFFF_FFFFu, cuzco.Frame[0]);
        Assert.Equal(0xFF00_0000u, cuzco.Frame[1]);
        Assert.Equal(0xFF00_0000u, cuzco.Frame[638]);
        Assert.Equal(0xFFFF_FFFFu, cuzco.Frame[639]);

        // 3a. Phase wrap / scroll: DDFSTRT=$2C, FMODE=3, BPLCON1=$0088 -> delayDots=16, startDot=-48 (pixel 48 at dot 0).
        Array.Clear(chipRam, 0x1000, 80);
        chipRam[0x1000 + 6] = 0x80; // pixel 48
        AmigaDenise wrap = CreateBus(AmigaChipset.Aga).Custom.Denise;
        SetAgaColor(wrap, 1, 0xFFFF_FFFFu);
        SetPlanePointer(wrap, 0, 0x1000);
        wrap.WriteRegister(0x1FC, 0x0003); // FMODE = 4x
        wrap.WriteRegister(0x08E, 0x2C81);
        wrap.WriteRegister(0x090, 0x2CC1);
        wrap.WriteRegister(0x092, 0x002C);
        wrap.WriteRegister(0x094, 0x00B4);
        wrap.WriteRegister(0x102, 0x0088); // delayDots = 16 -> startDot = -48
        wrap.WriteRegister(0x100, 0x9200); // HiRes, 1 bitplane
        wrap.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFFFF_FFFFu, wrap.Frame[0]);
        Assert.Equal(0xFF00_0000u, wrap.Frame[1]);

        // 3b. DDFSTRT=$28, FMODE=3, BPLCON1=0 -> startDot=-64 (pixel 64 at dot 0).
        Array.Clear(chipRam, 0x1000, 80);
        chipRam[0x1000 + 8] = 0x80; // pixel 64
        AmigaDenise ddf28 = CreateBus(AmigaChipset.Aga).Custom.Denise;
        SetAgaColor(ddf28, 1, 0xFFFF_FFFFu);
        SetPlanePointer(ddf28, 0, 0x1000);
        ddf28.WriteRegister(0x1FC, 0x0003); // FMODE = 4x
        ddf28.WriteRegister(0x08E, 0x2C81);
        ddf28.WriteRegister(0x090, 0x2CC1);
        ddf28.WriteRegister(0x092, 0x0028);
        ddf28.WriteRegister(0x094, 0x00B4);
        ddf28.WriteRegister(0x102, 0x0000);
        ddf28.WriteRegister(0x100, 0x9200); // HiRes, 1 bitplane
        ddf28.RenderScanline(chipRam, 0, bitplaneDma: true);
        Assert.Equal(0xFFFF_FFFFu, ddf28.Frame[0]);
        Assert.Equal(0xFF00_0000u, ddf28.Frame[1]);
    }

    [Fact]
    public void AgaHalfBandwidthBlitUsesAlternatingSlotMask()
    {
        byte[] rom = new byte[512 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaProfile profile = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m");
        AmigaMachine machine = AmigaMachine.Create(profile, rom);
        machine.Reset();
        AmigaBus bus = machine.Bus;
        bus.CiaA.WriteRegister(2, 0x01);
        bus.CiaA.WriteRegister(0, 0x00); // clear OVL so $1000 is Chip RAM

        // Advance past Refresh slots ($01..$07) and start a D-only half-bandwidth blit under BLTPRI=1.
        machine.Clock.Advance(16 * profile.ClockMultiplier);
        bus.Custom.WriteRegister(AmigaCustomChips.DmaconOffset, 0x8640); // DMAEN | BLTEN | BLTPRI
        bus.Custom.WriteRegister(0x040, 0x01F0); // D-only (half-bandwidth)
        bus.Custom.WriteRegister(0x054, 0x0000);
        bus.Custom.WriteRegister(0x056, 0x2000);
        bus.Custom.WriteRegister(0x058, 0x0440); // 16 * 64 words
        _ = bus.TakeStallCycles(0);

        // Slot 16 (Chip cycle 32, even) is taken -> waits 1 slot (4 CPU cycles at 2x) to free odd slot 17.
        machine.Clock.Advance(16 * profile.ClockMultiplier);
        _ = bus.ReadWordBigEndian(0x001000, M68kFunctionCode.SupervisorData);
        long evenStall = bus.TakeStallCycles(4);

        // Slot 17 (Chip cycle 34, odd) is free under (slot & 1) == 0 -> 0 stall.
        machine.Clock.Advance(2 * profile.ClockMultiplier);
        _ = bus.ReadWordBigEndian(0x001000, M68kFunctionCode.SupervisorData);
        long oddStall = bus.TakeStallCycles(4);

        // Slot 18 (Chip cycle 36, even) is taken again (would be 0 under broken ((slot >> 1) & 1) == 0).
        machine.Clock.Advance(2 * profile.ClockMultiplier);
        _ = bus.ReadWordBigEndian(0x001000, M68kFunctionCode.SupervisorData);
        long nextEvenStall = bus.TakeStallCycles(4);

        Assert.Equal(4, evenStall);
        Assert.Equal(0, oddStall);
        Assert.Equal(4, nextEvenStall);
    }

    [Fact]
    public void AgaOddSlotAccessDoesNotStallWhenEvenSlotsAreFreeAndTelemetryTracksActualStalls()
    {
        byte[] rom = new byte[512 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaProfile profile = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m");
        AmigaMachine machine = AmigaMachine.Create(profile, rom);
        machine.Reset();
        machine.Bus.CiaA.WriteRegister(2, 0x01);
        machine.Bus.CiaA.WriteRegister(0, 0x00); // clear OVL so $1000 is Chip RAM

        // Odd Refresh slot ($01, Chip cycle 2) with all even slots free and no Blitter: 0 stall.
        machine.Clock.Advance(2 * profile.ClockMultiplier);
        _ = machine.Bus.ReadWordBigEndian(0x001000, M68kFunctionCode.SupervisorData);
        Assert.Equal(0, machine.Bus.TakeStallCycles(4));

        // Complete the frame with no actual AGA stalls -> LastFrameCpuStallCycles stays 0.
        machine.Clock.Advance(profile.ProfileFrameCycles);
        Assert.Equal(0, machine.Bus.Custom.LastFrameCpuStallCycles);
    }
}
