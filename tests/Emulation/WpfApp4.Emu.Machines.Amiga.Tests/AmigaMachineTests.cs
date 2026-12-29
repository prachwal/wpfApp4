using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaMachineTests
{
    [Fact]
    public void Synthetic68000RomUsesOverlayThenClearsItThroughEffectiveCiaOutput()
    {
        byte[] rom = new byte[256 * 1024];
        rom[0] = 0x00; rom[1] = 0x07; rom[2] = 0xF0; rom[3] = 0x00; // SSP
        rom[4] = 0x00; rom[5] = 0x00; rom[6] = 0x01; rom[7] = 0x00; // PC
        byte[] program = [0x13, 0xFC, 0x00, 0x01, 0x00, 0xBF, 0xE2, 0x01,
                          0x13, 0xFC, 0x00, 0x00, 0x00, 0xBF, 0xE0, 0x01, 0x60, 0xFE];
        program.CopyTo(rom, 0x100);
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        machine.Machine.Run(120, CancellationToken.None);
        Assert.False(machine.Bus.OverlayEnabled);
        Assert.Equal(machine.Bus.ChipRam[0], machine.Bus.ReadByte(0, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void FrameClockAdvancesTodAndRestoresLineAndCpuState()
    {
        byte[] rom = new byte[256 * 1024];
        rom[0] = 0; rom[1] = 7; rom[2] = 0xF0; rom[3] = 0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom); machine.Reset();
        machine.Machine.Run(AmigaProfile.FrameCycles, CancellationToken.None);
        Assert.Equal(1, machine.Clock.TotalFrames);
        Assert.Equal(1u, machine.Bus.CiaA.Capture().Tod);
        AmigaMachineSnapshot snapshot = machine.Capture();
        machine.Machine.Run(1200, CancellationToken.None);
        machine.Restore(snapshot);
        Assert.Equal(snapshot.Line, machine.Clock.Line);
        Assert.Equal(snapshot.Cpu.State, machine.Machine.Cpu.Capture().State);
    }

    [Fact]
    public void TwoFullScalePaulaVoicesOnSameSideDoNotClip()
    {
        AmigaPaulaAudio paula = new();
        paula.Attach(_ => 0, (_, _) => { });
        // Drive AUD0 and AUD3 (both routed to left) in CPU-data mode at max volume (64) with full-scale +127 samples.
        paula.WriteRegister(0x0A6, 200); // AUD0PER
        paula.WriteRegister(0x0A8, 64);  // AUD0VOL
        paula.WriteRegister(0x0AA, 0x7F7F); // AUD0DAT (+127, +127)
        paula.WriteRegister(0x0D6, 200); // AUD3PER
        paula.WriteRegister(0x0D8, 64);  // AUD3VOL
        paula.WriteRegister(0x0DA, 0x7F7F); // AUD3DAT (+127, +127)

        paula.Advance(400);
        Span<short> stereo = stackalloc short[8];
        int frames = paula.ReadStereoSamples(stereo);
        Assert.True(frames > 0);
        Assert.Equal((short)32512, stereo[0]); // (127*256 + 127*256) >> 1 = 32512, no clipping at 32767
        Assert.Equal((short)0, stereo[1]);
    }

    [Fact]
    public void PalInterlaceAlternatesLongAndShortFrames()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();

        // Enable LACE (BPLCON0 bit 2) while LongFrame starts true.
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x100, 0x1004, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData);
        Assert.True(machine.Clock.LongFrame);

        // Long interlaced frame takes 313 lines, so 312 lines stops at line 312.
        machine.Clock.Advance(AmigaProfile.FrameCycles);
        Assert.Equal(312, machine.Clock.Line);
        Assert.Equal(0, machine.Clock.TotalFrames);
        Assert.True(machine.Clock.LongFrame);

        // Line 313 completes the long frame and flips to the short field.
        machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
        Assert.Equal(0, machine.Clock.Line);
        Assert.Equal(1, machine.Clock.TotalFrames);
        Assert.False(machine.Clock.LongFrame);

        // Short interlaced frame takes 312 lines and flips back to the long field.
        machine.Clock.Advance(AmigaProfile.FrameCycles);
        Assert.Equal(0, machine.Clock.Line);
        Assert.Equal(2, machine.Clock.TotalFrames);
        Assert.True(machine.Clock.LongFrame);

        // Without LACE, LongFrame stays true and frames are 312 lines.
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x100, 0x1000, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData);
        machine.Clock.Advance(AmigaProfile.FrameCycles);
        Assert.Equal(0, machine.Clock.Line);
        Assert.Equal(3, machine.Clock.TotalFrames);
        Assert.True(machine.Clock.LongFrame);
    }

    [Fact]
    public void VposwSetsLongFrameAndSnapshotRestoreAllowsLine312()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();

        // VPOSW ($02A) controls LOF bit 15 reflected in VPOSR ($004).
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x02A, 0x0000, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData);
        Assert.False(machine.Clock.LongFrame);
        Assert.Equal(0, machine.Bus.ReadWordBigEndian(AmigaBus.CustomStart + 0x004, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData) & 0x8000);

        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x02A, 0x8000, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData);
        Assert.True(machine.Clock.LongFrame);
        Assert.Equal(0x8000, machine.Bus.ReadWordBigEndian(AmigaBus.CustomStart + 0x004, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData) & 0x8000);

        // Capture at line 312 on a long LACE frame and restore it cleanly.
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x100, 0x1004, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData);
        machine.Clock.Advance(AmigaProfile.FrameCycles);
        Assert.Equal(312, machine.Clock.Line);
        AmigaMachineSnapshot snapshot = machine.Capture();

        machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 10);
        Assert.NotEqual(312, machine.Clock.Line);

        machine.Restore(snapshot);
        Assert.Equal(312, machine.Clock.Line);
        Assert.True(machine.Clock.LongFrame);

        Assert.Throws<ArgumentException>(() => machine.Restore(snapshot with { Line = AmigaProfile.LinesPerLongFrame }));
    }

    [Fact]
    public void CompositeModeDefaultsToRgbAndCopiesBitExactInRgbMode()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);

        Assert.Equal(AmigaVideoOutputMode.Rgb, machine.VideoOutputMode);

        // Set a distinct non-black color in Denise's frame via COLOR00 and render a frame.
        machine.Bus.Custom.Denise.WriteRegister(0x180, 0x0F00);
        machine.Clock.Advance(AmigaProfile.FrameCycles);

        uint[] frame = new uint[AmigaProfile.Width * AmigaProfile.Height];
        machine.CopyFrameTo(frame);
        Assert.Equal(machine.Bus.Custom.Denise.Frame.ToArray(), frame);
    }

    [Fact]
    public void CompositeModePreservesFlatBlackAndWhiteAndSoftensVerticalEdge()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.VideoOutputMode = AmigaVideoOutputMode.Composite;

        uint[] output = new uint[AmigaProfile.Width * AmigaProfile.Height];

        // Solid flat black frame remains exact 0xFF000000.
        machine.Bus.Custom.Denise.WriteRegister(0x180, 0x0000);
        machine.Clock.Advance(AmigaProfile.FrameCycles);
        machine.CopyFrameTo(output);
        Assert.Equal(0xFF000000u, output[0]);
        Assert.Equal(0xFF000000u, output[AmigaProfile.Width + 10]);

        // Solid flat white frame remains exact 0xFFFFFFFF.
        machine.Bus.Custom.Denise.WriteRegister(0x180, 0x0FFF);
        machine.Clock.Advance(AmigaProfile.FrameCycles);
        machine.CopyFrameTo(output);
        Assert.Equal(0xFFFFFFFFu, output[0]);
        Assert.Equal(0xFFFFFFFFu, output[AmigaProfile.Width + 10]);

        // Create a sharp vertical red-to-black edge using Copper mid-line COLOR00 split.
        // Line 0x40 (row > 0): COLOR00 = red ($0F00), wait HPOS $50, COLOR00 = black ($0000).
        int row = 20;
        int line = AmigaProfile.FirstVisibleLine + row;
        byte[] chip = machine.Bus.ChipRam;
        int cop = 0x1000;
        // MOVE $0F00, COLOR00 ($0180)
        chip[cop + 0] = 0x01; chip[cop + 1] = 0x80; chip[cop + 2] = 0x0F; chip[cop + 3] = 0x00;
        // WAIT line, hpos $60
        chip[cop + 4] = (byte)line; chip[cop + 5] = 0x61; chip[cop + 6] = 0xFF; chip[cop + 7] = 0xFE;
        // MOVE $0000, COLOR00 ($0180)
        chip[cop + 8] = 0x01; chip[cop + 9] = 0x80; chip[cop + 10] = 0x00; chip[cop + 11] = 0x00;
        // WAIT end ($FFFF, $FFFE)
        chip[cop + 12] = 0xFF; chip[cop + 13] = 0xFF; chip[cop + 14] = 0xFF; chip[cop + 15] = 0xFE;

        machine.Bus.Custom.WriteRegister(0x080, 0x0000); // COP1LCH
        machine.Bus.Custom.WriteRegister(0x082, (ushort)cop); // COP1LCL
        machine.Bus.Custom.WriteRegister(0x096, 0x8280); // DMAEN | COPEN
        machine.Clock.Advance(AmigaProfile.FrameCycles);

        uint[] rgb = new uint[AmigaProfile.Width * AmigaProfile.Height];
        machine.VideoOutputMode = AmigaVideoOutputMode.Rgb;
        machine.CopyFrameTo(rgb);

        machine.VideoOutputMode = AmigaVideoOutputMode.Composite;
        machine.CopyFrameTo(output);

        int rowStart = 2 * row * AmigaProfile.Width;
        int edgeX = -1;
        for (int x = 1; x < AmigaProfile.Width - 1; x++)
        {
            if (rgb[rowStart + x - 1] != rgb[rowStart + x])
            {
                edgeX = x;
                break;
            }
        }
        Assert.True(edgeX > 0, "Expected a sharp vertical color edge in RGB output.");

        // Alpha is always 0xFF across the frame and the edge is horizontally softened relative to RGB.
        Assert.Equal(0xFF000000u, output[rowStart + edgeX] & 0xFF000000u);
        Assert.NotEqual(rgb[rowStart + edgeX], output[rowStart + edgeX]);
        Assert.NotEqual(rgb[rowStart + edgeX - 1], output[rowStart + edgeX - 1]);
    }
}
