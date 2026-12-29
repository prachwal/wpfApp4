using System.Text.Json;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

// Amiga Hardware Reference Manual: display window (DIWSTRT/DIWSTOP), data fetch (DDFSTRT/DDFSTOP), BPLCON1 scroll,
// BPLCON2 priority, dual playfield, HAM and EHB, and interlace (LACE with LOF in VPOSR).
public sealed class AmigaDenisePlayfieldTests
{
    private const uint Green = 0xFF00FF00, Red = 0xFFFF0000, Blue = 0xFF0000FF, Black = 0xFF000000;

    [Fact]
    public void DdfStrtMovesTheFirstFetchedPixelAndDdfStopSetsTheWordCount()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0F0); Color(denise, 1, 0xF00); denise.WriteRegister(0x100, 0x1000);
        Plane(denise, 0, 0x1000); chip[0x1000] = 0x80;
        denise.WriteRegister(0x092, 0x40); // (0x40 * 2 + 17 - 0x81) * 2 = frame dot 32
        denise.RenderScanline(chip, 0);
        Assert.Equal(Green, denise.Frame[31]);
        Assert.Equal(Red, denise.Frame[32]);
        Assert.Equal(Red, denise.Frame[33]);
        Assert.Equal(Green, denise.Frame[34]);
        Assert.Equal(0x1000u + 19 * 2, denise.Capture().BitplanePointers[0]); // (0xD0 - 0x40) / 8 + 1 = 19 words

        AmigaDenise shortWindow = new(); Fill(chip, 0x1000, 40, 0xFF);
        Color(shortWindow, 0, 0x0F0); Color(shortWindow, 1, 0xF00); shortWindow.WriteRegister(0x100, 0x1000);
        Plane(shortWindow, 0, 0x1000);
        shortWindow.WriteRegister(0x094, 0xA8); // 15 words: frame dots 0 to 479 are fetched
        shortWindow.RenderScanline(chip, 0);
        Assert.Equal(Red, shortWindow.Frame[479]);
        Assert.Equal(Green, shortWindow.Frame[480]); // outside the fetch: COLOR00
        Assert.Equal(0x1000u + 15 * 2, shortWindow.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void HiresFetchStartsAtDdfStrtTimesTwoPlusNineAndCountsFourColourClocksAWord()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0F0); Color(denise, 1, 0xF00);
        denise.WriteRegister(0x100, 0x9000);
        denise.WriteRegister(0x092, 0x40); denise.WriteRegister(0x094, 0xD4); // (0x40 * 2 + 9 - 0x81) * 2 = dot 16; 40 words
        Plane(denise, 0, 0x1000); chip[0x1000] = 0x80;
        denise.RenderScanline(chip, 0);
        Assert.Equal(Green, denise.Frame[15]);
        Assert.Equal(Red, denise.Frame[16]);
        Assert.Equal(Green, denise.Frame[17]);
        Assert.Equal(0x1000u + 80, denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void HorizontalDisplayWindowShowsColour00OutsideItsStartAndStop()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0F0); Color(denise, 1, 0xF00);
        denise.WriteRegister(0x100, 0x1000);
        denise.WriteRegister(0x08E, 0x2C91); // start H $91: (0x91 - 0x81) * 2 = dot 32
        denise.WriteRegister(0x090, 0x2CA1); // stop H $1A1: dot 576
        Plane(denise, 0, 0x1000); Fill(chip, 0x1000, 40, 0xFF);
        denise.RenderScanline(chip, 0);
        Assert.Equal(Green, denise.Frame[31]);
        Assert.Equal(Red, denise.Frame[32]);
        Assert.Equal(Red, denise.Frame[575]);
        Assert.Equal(Green, denise.Frame[576]);
    }

    [Fact]
    public void VerticalDisplayWindowShowsColour00AboveItAndDoesNotAdvanceThePointers()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0F0); Color(denise, 1, 0xF00);
        denise.WriteRegister(0x100, 0x1000);
        denise.WriteRegister(0x08E, 0x3081); // starts at beam line $30: picture row 4
        Plane(denise, 0, 0x1000); Fill(chip, 0x1000, 40, 0xFF);
        for (int row = 0; row < 4; row++) denise.RenderScanline(chip, row);
        Assert.Equal(0x1000u, denise.Capture().BitplanePointers[0]);
        Assert.Equal(Green, denise.Frame[0]);
        Assert.Equal(Green, denise.Frame[7 * AmigaProfile.Width]);
        denise.RenderScanline(chip, 4);
        Assert.Equal(Red, denise.Frame[8 * AmigaProfile.Width]);
        Assert.Equal(0x1000u + 40, denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void PointersAdvanceOnLinesAboveAndBelowThePicture()
    {
        AmigaDenise above = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        above.WriteRegister(0x100, 0x1000);
        above.WriteRegister(0x08E, 0x1081); // beam line $10 opens the window during PAL vertical blank
        Plane(above, 0, 0x1000);
        for (int beam = 0; beam < 25; beam++) above.RenderScanline(chip, beam - AmigaProfile.FirstVisibleLine);
        Assert.Equal(0x1000u, above.Capture().BitplanePointers[0]);
        for (int beam = 25; beam < AmigaProfile.FirstVisibleLine; beam++)
            above.RenderScanline(chip, beam - AmigaProfile.FirstVisibleLine);
        Assert.Equal(0x1000u + (AmigaProfile.FirstVisibleLine - 25) * 40, above.Capture().BitplanePointers[0]);
        Assert.Equal(0u, above.Frame[0]); // nothing drawn outside the frame

        AmigaDenise below = new();
        below.WriteRegister(0x100, 0x1000);
        below.WriteRegister(0x090, 0x40C1); // vertical stop $140 (V8 = not V7): picture rows up to 275
        Plane(below, 0, 0x1000);
        for (int row = 0; row < 276; row++) below.RenderScanline(chip, row);
        Assert.Equal(0x1000u + 276 * 40, below.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void VerticalDisplayWindowChangesOnlyAtAMatchingBeamLine()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, 0x1000);
        Plane(denise, 0, 0x1000);
        denise.RenderScanline(chip, 0); // opens at the default VSTART $2C
        denise.WriteRegister(0x08E, 0x8181); // move VSTART ahead of the beam without closing the window
        denise.RenderScanline(chip, 1);
        Assert.Equal(0x1000u + 2 * 40, denise.Capture().BitplanePointers[0]);

        AmigaDenise restored = new();
        restored.Restore(denise.Capture());
        restored.RenderScanline(chip, 2);
        Assert.Equal(0x1000u + 3 * 40, restored.Capture().BitplanePointers[0]);
        restored.WriteRegister(0x090, 0x80C1);
        for (int beam = 0x2F; beam < 0x81; beam++) restored.RenderScanline(chip, beam - AmigaProfile.FirstVisibleLine);
        Assert.Equal(0x1000u + (0x80 - 0x2C) * 40, restored.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void VerticalBlankResetsTheWindowAfterOverscan()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, 0x1000);
        denise.WriteRegister(0x090, 0x40C1); // VSTOP $140 never matches in the PAL frame
        Plane(denise, 0, 0x1000);
        for (int beam = 0x2C; beam < AmigaProfile.LinesPerFrame; beam++)
            denise.RenderScanline(chip, beam - AmigaProfile.FirstVisibleLine);
        uint afterOverscan = 0x1000u + (AmigaProfile.LinesPerFrame - 0x2C) * 40;
        Assert.Equal(afterOverscan, denise.Capture().BitplanePointers[0]);

        for (int beam = 0; beam < 0x2C; beam++) denise.RenderScanline(chip, beam - AmigaProfile.FirstVisibleLine);
        Assert.Equal(afterOverscan, denise.Capture().BitplanePointers[0]);
        denise.RenderScanline(chip, 0);
        Assert.Equal(afterOverscan + 40, denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void ScrollOfAnOddPlaneDelaysItByLoResPixels()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0F0); Color(denise, 1, 0xF00);
        denise.WriteRegister(0x100, 0x1000); denise.WriteRegister(0x102, 0x0001); // plane 1, delay 1 LoRes pixel = 2 dots
        Plane(denise, 0, 0x1000); chip[0x1000] = 0x80;
        denise.RenderScanline(chip, 0);
        Assert.Equal(Green, denise.Frame[1]);
        Assert.Equal(Red, denise.Frame[2]);
        Assert.Equal(Red, denise.Frame[3]);
        Assert.Equal(Green, denise.Frame[4]);
    }

    [Fact]
    public void ScrollOfAnEvenPlaneUsesTheHighNibble()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0F0); Color(denise, 2, 0x00F);
        denise.WriteRegister(0x100, 0x2000); denise.WriteRegister(0x102, 0x0020); // plane 2 (even) delay 2 = 4 dots
        Plane(denise, 0, 0x1000); Plane(denise, 1, 0x2000); chip[0x2000] = 0x80;
        denise.RenderScanline(chip, 0);
        Assert.Equal(Green, denise.Frame[3]);
        Assert.Equal(Blue, denise.Frame[4]);
        Assert.Equal(Blue, denise.Frame[5]);
        Assert.Equal(Green, denise.Frame[6]);
    }

    [Fact]
    public void HiresScrollMovesByTwoHiresDotsPerUnit()
    {
        // Hardware Reference Manual: BPLCON1 scrolls in steps of 2 HiRes pixels, in HiRes as in LoRes.
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0F0); Color(denise, 1, 0xF00);
        denise.WriteRegister(0x100, 0x9000); denise.WriteRegister(0x092, 0x3C); denise.WriteRegister(0x094, 0xD4);
        denise.WriteRegister(0x102, 0x0001);
        Plane(denise, 0, 0x1000); chip[0x1000] = 0x80;
        denise.RenderScanline(chip, 0);
        Assert.Equal(Green, denise.Frame[1]);
        Assert.Equal(Red, denise.Frame[2]);   // the one HiRes pixel of the picture, delayed 2 dots
        Assert.Equal(Green, denise.Frame[3]); // the next pixel is colour 0
    }

    [Fact]
    public void NonInterlacedFrameHasIdenticalRowPairsAndSwitchingLaceLeavesNoStaleRows()
    {
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        AmigaDenise denise = new();
        Color(denise, 1, 0xF00); Color(denise, 2, 0x00F); Color(denise, 3, 0x0F0);
        denise.WriteRegister(0x100, 0x2000); // two planes
        Plane(denise, 0, 0x1000); Plane(denise, 1, 0x2000);
        for (int i = 0; i < 40; i++) { chip[0x1000 + i] = (byte)(0x55 + i); chip[0x2000 + i] = (byte)(0xAA ^ i); }

        for (int row = 0; row < AmigaProfile.PictureLines; row++) denise.RenderScanline(chip, row);
        AssertRowPairs(denise.Frame);

        // LACE on: each field writes its own rows; the other field keeps the previous content.
        denise.WriteRegister(0x100, 0x2004);
        Plane(denise, 0, 0x1000); Plane(denise, 1, 0x2000);
        for (int row = 0; row < AmigaProfile.PictureLines; row++) denise.RenderScanline(chip, row, true, longField: true);
        denise.WriteRegister(0x100, 0x2004);
        Plane(denise, 0, 0x1000); Plane(denise, 1, 0x2000);
        for (int row = 0; row < AmigaProfile.PictureLines; row++) denise.RenderScanline(chip, row, true, longField: false);

        // LACE off again: every picture line is redrawn, so every row pair must be identical again with no LACE leftovers.
        denise.WriteRegister(0x100, 0x2000);
        Plane(denise, 0, 0x1000); Plane(denise, 1, 0x2000);
        for (int row = 0; row < AmigaProfile.PictureLines; row++) denise.RenderScanline(chip, row);
        AssertRowPairs(denise.Frame);
        Assert.Equal(denise.Frame.Slice(0, AmigaProfile.Width).ToArray(), denise.Capture().Frame.AsSpan(0, AmigaProfile.Width).ToArray());
    }

    private static void AssertRowPairs(ReadOnlySpan<uint> frame)
    {
        for (int row = 0; row < AmigaProfile.PictureLines; row++)
            Assert.True(frame.Slice(2 * row * AmigaProfile.Width, AmigaProfile.Width).SequenceEqual(frame.Slice((2 * row + 1) * AmigaProfile.Width, AmigaProfile.Width)), $"row {row}");
    }

    [Fact]
    public void DualPlayfieldPf1IsInFrontUnlessPf2PriorityIsSet()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x00F); Color(denise, 1, 0x0F0); Color(denise, 9, 0xF00);
        denise.WriteRegister(0x100, 0x2400);
        Plane(denise, 0, 0x1000); Plane(denise, 1, 0x1100);
        chip[0x1000] = 0x90; // PF1 on pixels 0 and 3
        chip[0x1100] = 0xC0; // PF2 on pixels 0 and 1
        denise.RenderScanline(chip, 0);
        Assert.Equal(Green, denise.Frame[0]);  // both: PF1 colour 1
        Assert.Equal(Red, denise.Frame[2]);    // PF2 only: colour 9
        Assert.Equal(Blue, denise.Frame[4]);   // neither: COLOR00
        Assert.Equal(Green, denise.Frame[6]);  // PF1 only: colour 1

        denise.WriteRegister(0x104, 0x0040);   // PF2PRI
        Plane(denise, 0, 0x1000); Plane(denise, 1, 0x1100); // the first line advanced the pointers
        denise.RenderScanline(chip, 0);
        Assert.Equal(Red, denise.Frame[0]);
        Assert.Equal(Red, denise.Frame[2]);
        Assert.Equal(Green, denise.Frame[6]);
    }

    [Fact]
    public void HamHoldsTheColourAndChangesOneComponentPerPixel()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0F00); Color(denise, 5, 0x0ABC);
        denise.WriteRegister(0x100, 0x6800); // six planes, HOMOD
        WritePlanes(denise, chip, 6, [26, 37, 48, 5]);
        denise.RenderScanline(chip, 0);
        Assert.Equal(0xFFFF00AAu, denise.Frame[0]); // control 01 (blue) with data 10 on the red held from COLOR00
        Assert.Equal(0xFFFF00AAu, denise.Frame[1]);
        Assert.Equal(0xFF5500AAu, denise.Frame[2]); // control 10 (red) with data 5
        Assert.Equal(0xFF5500AAu, denise.Frame[4]); // control 11 (green) with data 0: only green changes
        Assert.Equal(0xFFAABBCCu, denise.Frame[6]); // control 00: palette entry 5
    }

    [Fact]
    public void HamCarriesHeldColourFromFetchedPixelsLeftOfFrame()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, 0x6800); // six planes, HOMOD
        denise.WriteRegister(0x102, 0x0012); // different odd/even plane scrolls
        denise.WriteRegister(0x092, 0x18);   // first fetched LoRes pixel is x = -64

        int[] values = [47, 48]; // x=-1 sets red to 15; x=0 changes green and keeps red
        int[] positions = [-1, 0];
        for (int plane = 0; plane < 6; plane++)
        {
            uint pointer = 0x1000u + (uint)plane * 0x100;
            Plane(denise, plane, pointer);
            int groupStart = -64 + ((plane & 1) == 0 ? 2 : 1);
            for (int i = 0; i < positions.Length; i++)
            {
                if (((values[i] >> plane) & 1) == 0) continue;
                int sourceX = positions[i] - groupStart;
                chip[pointer + (uint)(sourceX >> 3)] |= (byte)(0x80 >> (sourceX & 7));
            }
        }

        denise.RenderScanline(chip, 0);

        Assert.Equal(0xFFFF0000u, denise.Frame[0]);
        Assert.Equal(0xFFFF0000u, denise.Frame[1]);
    }

    [Fact]
    public void SixPlaneEhbShowsEntriesThirtyTwoToSixtyThreeAtHalfBrightness()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 5, 0x0FFF);
        denise.WriteRegister(0x100, 0x6000); // six planes, no HOMOD, no DBLPF
        WritePlanes(denise, chip, 6, [37, 5]);
        denise.RenderScanline(chip, 0);
        Assert.Equal(0xFF777777u, denise.Frame[0]); // entry 5 at half brightness: 7 of 15 per component
        Assert.Equal(0xFFFFFFFFu, denise.Frame[2]); // index 5 itself: full brightness
    }

    [Fact]
    public void InterlaceWritesTheRowOfItsFieldAndWithoutInterlaceBothRows()
    {
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        AmigaDenise longField = Denise1Pixel(chip, 0x1004);
        longField.RenderScanline(chip, 0, longField: true);
        Assert.Equal(Red, longField.Frame[0]);
        Assert.Equal(0u, longField.Frame[AmigaProfile.Width]);

        AmigaDenise shortField = Denise1Pixel(chip, 0x1004);
        shortField.RenderScanline(chip, 0, longField: false);
        Assert.Equal(0u, shortField.Frame[0]);
        Assert.Equal(Red, shortField.Frame[AmigaProfile.Width]);

        AmigaDenise plain = Denise1Pixel(chip, 0x1000);
        plain.RenderScanline(chip, 0);
        Assert.True(plain.Frame.Slice(0, AmigaProfile.Width).SequenceEqual(plain.Frame.Slice(AmigaProfile.Width, AmigaProfile.Width)));
    }

    [Fact]
    public void NewRegistersSurviveASnapshot()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 1, 0xF00);
        denise.WriteRegister(0x08E, 0x2C91); denise.WriteRegister(0x090, 0x2CA1);
        denise.WriteRegister(0x092, 0x40); denise.WriteRegister(0x094, 0xC0);
        denise.WriteRegister(0x102, 0x0021); denise.WriteRegister(0x104, 0x0044);
        Plane(denise, 0, 0x1000); Fill(chip, 0x1000, 40, 0xFF);
        denise.RenderScanline(chip, 0);

        AmigaDeniseSnapshot snapshot = denise.Capture();
        Assert.Equal((ushort)0x2C91, snapshot.DiwStrt);
        Assert.Equal((ushort)0x2CA1, snapshot.DiwStop);
        Assert.Equal((ushort)0x40, snapshot.DdfStrt);
        Assert.Equal((ushort)0xC0, snapshot.DdfStop);
        Assert.Equal((ushort)0x21, snapshot.Bplcon1);
        Assert.Equal((ushort)0x44, snapshot.Bplcon2);

        AmigaDenise restored = new(); restored.Restore(snapshot);
        AmigaDeniseSnapshot again = restored.Capture();
        Assert.Equal(snapshot.DdfStop, again.DdfStop);
        Assert.Equal(snapshot.Bplcon2, again.Bplcon2);
        Assert.True(denise.Frame.SequenceEqual(restored.Frame));
    }

    [Fact]
    public void SaveStateFromBeforeTheInterlaceFrameLoadsWithTheStandardRegisters()
    {
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        AmigaDenise source = new();
        Color(source, 1, 0xF00); Plane(source, 0, 0x1000);
        AmigaDeniseSnapshot now = source.Capture();

        // The 640x256 frame and no new registers, as the save state of the previous version wrote it.
        uint[] pictureFrame = new uint[AmigaProfile.Width * AmigaProfile.PictureLines];
        Array.Fill(pictureFrame, Red);
        AmigaDeniseSnapshot old = new(now.Colors, now.BitplanePointers, pictureFrame, now.Bplcon0, now.Bpl1Mod, now.Bpl2Mod);
        JsonObject json = (JsonObject)JsonNode.Parse(JsonSerializer.Serialize(old))!;
        foreach (string key in new[] { "DiwStrt", "DiwStop", "DdfStrt", "DdfStop", "Bplcon1", "Bplcon2" }) json.Remove(key);
        AmigaDeniseSnapshot loaded = JsonSerializer.Deserialize<AmigaDeniseSnapshot>(json.ToJsonString())!;

        AmigaDenise restored = new();
        restored.Restore(loaded);
        Assert.Equal(Red, restored.Frame[0]);
        Assert.Equal(Red, restored.Frame[AmigaProfile.Width]);   // both rows of the picture line
        Assert.Equal(Red, restored.Frame[(AmigaProfile.PictureLines * 2 - 1) * AmigaProfile.Width]);
        AmigaDeniseSnapshot state = restored.Capture();
        Assert.Equal((ushort)0x2C81, state.DiwStrt);
        Assert.Equal((ushort)0x2CC1, state.DiwStop);
        Assert.Equal((ushort)0x38, state.DdfStrt);
        Assert.Equal((ushort)0xD0, state.DdfStop);
        Assert.Equal(0x1000u, state.BitplanePointers[0]);
    }

    [Fact]
    public void MachineSnapshotWithoutLongFrameLoadsAsFieldOne()
    {
        AmigaMachine machine = CreateMachine();
        AmigaMachineSnapshot snapshot = machine.Capture();
        uint[] pictureFrame = new uint[AmigaProfile.Width * AmigaProfile.PictureLines];
        AmigaDeniseSnapshot oldDenise = new(snapshot.Denise.Colors, snapshot.Denise.BitplanePointers, pictureFrame,
            snapshot.Denise.Bplcon0, snapshot.Denise.Bpl1Mod, snapshot.Denise.Bpl2Mod);
        AmigaMachineSnapshot old = new(snapshot.Cpu, snapshot.Bus, oldDenise, snapshot.Line, snapshot.LineCycleRemainder,
            snapshot.EClockRemainder, snapshot.TotalFrames);

        machine.Clock.Advance(AmigaProfile.FrameCycles); // no LACE: the field stays long
        WriteCustom(machine, 0x100, 0x1004);
        machine.Clock.Advance(AmigaProfile.LongFrameCycles); // LACE long frame: 313 lines
        Assert.False(machine.Clock.LongFrame);
        machine.Restore(old);
        Assert.True(machine.Clock.LongFrame);
    }

    [Fact]
    public void LongFrameFlipsEveryFrameWhileLaceIsSetAndVposrReportsIt()
    {
        AmigaMachine machine = CreateMachine();
        Assert.Equal(0x8000, ReadCustom(machine, 0x004) & 0x8000);
        WriteCustom(machine, 0x100, 0x1004);
        machine.Clock.Advance(AmigaProfile.LongFrameCycles); // long field: 313 lines
        Assert.False(machine.Clock.LongFrame);
        Assert.Equal(0, ReadCustom(machine, 0x004) & 0x8000);
        machine.Clock.Advance(AmigaProfile.FrameCycles); // short field: 312 lines
        Assert.True(machine.Clock.LongFrame);
        Assert.Equal(0x8000, ReadCustom(machine, 0x004) & 0x8000);

        WriteCustom(machine, 0x100, 0x1000);
        machine.Clock.Advance(AmigaProfile.FrameCycles);
        Assert.True(machine.Clock.LongFrame); // without LACE the field stays long
        Assert.Equal(0x8000, ReadCustom(machine, 0x004) & 0x8000);
    }

    [Fact]
    public void MachineFrameIs640By512()
    {
        AmigaMachine machine = CreateMachine();
        Assert.Equal((640, 512), machine.FrameSize);
        Assert.Throws<ArgumentException>(() => { machine.CopyFrameTo(new uint[AmigaProfile.Width * AmigaProfile.PictureLines]); });
    }

    [Theory]
    [InlineData((ushort)0x0038, (ushort)0x00D0, 20, 40)]   // the default LoRes window
    [InlineData((ushort)0x0039, (ushort)0x00D0, 20, 40)]   // bits 1-0 ignored: $39 fetches as $38
    [InlineData((ushort)0x003C, (ushort)0x00D0, 20, 40)]   // HiRes $3C/$D0: 40 words
    [InlineData((ushort)0x003C, (ushort)0x00D4, 20, 40)]   // HiRes $3C/$D4: 40 words
    [InlineData((ushort)0x0000, (ushort)0x00D8, 25, 50)]   // start below $18 is $18
    [InlineData((ushort)0x0038, (ushort)0x00F0, 21, 42)]   // stop above $D8 is $D8
    [InlineData((ushort)0x0080, (ushort)0x0040, 12, 24)]   // stop before start is $D8
    [InlineData((ushort)0x00F8, (ushort)0x00D0, 1, 2)]     // start above $D8 is $D8, never a negative fetch
    public void FetchWindowIsWholeUnitsWithTheHardwareLimits(ushort ddfStrt, ushort ddfStop, int loresWords, int hiresWords)
    {
        // Pointer advance per line with modulo 0 is 2 bytes per word; a HiRes line of 40 words advances 80 bytes.
        AmigaDenise lores = new();
        lores.WriteRegister(0x100, 0x1000); lores.WriteRegister(0x092, ddfStrt); lores.WriteRegister(0x094, ddfStop); Plane(lores, 0, 0x1000);
        lores.RenderScanline(new byte[AmigaProfile.ChipRamBytes], 0);
        Assert.Equal(0x1000u + (uint)loresWords * 2, lores.Capture().BitplanePointers[0]);

        AmigaDenise hires = new();
        hires.WriteRegister(0x100, 0x9000); hires.WriteRegister(0x092, ddfStrt); hires.WriteRegister(0x094, ddfStop); Plane(hires, 0, 0x1000);
        hires.RenderScanline(new byte[AmigaProfile.ChipRamBytes], 0);
        Assert.Equal(0x1000u + (uint)hiresWords * 2, hires.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void HiresStandardWindowAdvancesThePointerEightyBytesALineWithZeroModulo()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, 0x9000); denise.WriteRegister(0x092, 0x3C); denise.WriteRegister(0x094, 0xD0);
        Plane(denise, 0, 0x1000);
        for (int row = 0; row < 3; row++) denise.RenderScanline(chip, row);
        Assert.Equal(0x1000u + 3 * 80, denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void BitplanePointersAndModulosIgnoreTheirOddBits()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, 0x2000);
        Plane(denise, 0, 0x1001); Plane(denise, 1, 0x2001);
        denise.WriteRegister(0x108, 3); denise.WriteRegister(0x10A, 5);

        AmigaDeniseSnapshot before = denise.Capture();
        Assert.Equal(0x1000u, before.BitplanePointers[0]);
        Assert.Equal(0x2000u, before.BitplanePointers[1]);
        Assert.Equal((short)2, before.Bpl1Mod);
        Assert.Equal((short)4, before.Bpl2Mod);

        denise.RenderScanline(chip, 0);
        AmigaDeniseSnapshot after = denise.Capture();
        Assert.Equal(0x1000u + 40 + 2, after.BitplanePointers[0]);
        Assert.Equal(0x2000u + 40 + 4, after.BitplanePointers[1]);
        Assert.All(after.BitplanePointers, pointer => Assert.Equal(0u, pointer & 1));
    }

    [Fact]
    public void VerticalStopUsesTheOtherHalfOfV8WhenV7IsSet()
    {
        // DIWSTOP $F4C1: V7 set, so V8 = 0 and the window closes at beam line $F4 (picture row 200).
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, 0x1000);
        denise.WriteRegister(0x090, 0xF4C1);
        Plane(denise, 0, 0x1000);
        for (int row = 0; row < AmigaProfile.PictureLines; row++) denise.RenderScanline(chip, row);
        Assert.Equal(0x1000u + 200 * 40, denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void HiresScrollUsesOnlyTheLowThreeBitsOfEachNibble()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0F0); Color(denise, 1, 0xF00);
        denise.WriteRegister(0x100, 0x9000); denise.WriteRegister(0x092, 0x3C); denise.WriteRegister(0x094, 0xD4);
        denise.WriteRegister(0x102, 0x0009); // low nibble 9 = 1 unit: 2 dots
        Plane(denise, 0, 0x1000); chip[0x1000] = 0x80;
        denise.RenderScanline(chip, 0);
        Assert.Equal(Green, denise.Frame[1]);
        Assert.Equal(Red, denise.Frame[2]);

        AmigaDenise eight = new();
        Color(eight, 0, 0x0F0); Color(eight, 1, 0xF00);
        eight.WriteRegister(0x100, 0x9000); eight.WriteRegister(0x092, 0x3C); eight.WriteRegister(0x094, 0xD4);
        eight.WriteRegister(0x102, 0x0008); // 8 repeats 0: no scroll in HiRes
        Plane(eight, 0, 0x1000);
        eight.RenderScanline(chip, 0);
        Assert.Equal(Red, eight.Frame[0]);
    }

    [Fact]
    public void OcsLoresUnalignedDdfStrtAppliesHardwareDelayOffset()
    {
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];

        // DDFSTRT=$34, FMODE=0, LoRes, BPLCON1=0 -> raw=-16, block=32, effective=0 (pixel 0 at dot 0).
        AmigaDenise noScroll = new();
        Color(noScroll, 0, 0x0F0); Color(noScroll, 1, 0xF00);
        noScroll.WriteRegister(0x100, 0x1000);
        noScroll.WriteRegister(0x092, 0x0034);
        noScroll.WriteRegister(0x102, 0x0000);
        Plane(noScroll, 0, 0x1000);
        chip[0x1000] = 0x80; // LoRes pixel 0
        noScroll.RenderScanline(chip, 0);
        Assert.Equal(Red, noScroll.Frame[0]);
        Assert.Equal(Red, noScroll.Frame[1]);
        Assert.Equal(Green, noScroll.Frame[2]);

        // DDFSTRT=$34, FMODE=0, LoRes, BPLCON1=$0088 -> delayDots=16, effective=-16 (LoRes pixel 8 at dot 0).
        AmigaDenise scrolled = new();
        Color(scrolled, 0, 0x0F0); Color(scrolled, 1, 0xF00);
        scrolled.WriteRegister(0x100, 0x1000);
        scrolled.WriteRegister(0x092, 0x0034);
        scrolled.WriteRegister(0x102, 0x0088);
        Plane(scrolled, 0, 0x1000);
        chip[0x1000] = 0x00;
        chip[0x1001] = 0x80; // LoRes pixel 8
        scrolled.RenderScanline(chip, 0);
        Assert.Equal(Red, scrolled.Frame[0]);
        Assert.Equal(Red, scrolled.Frame[1]);
        Assert.Equal(Green, scrolled.Frame[2]);
    }

    [Fact]
    public void LoresScrollUsesAllFourBits()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0F0); Color(denise, 1, 0xF00);
        denise.WriteRegister(0x100, 0x1000); denise.WriteRegister(0x102, 0x0008); // 8 LoRes units = 16 dots
        Plane(denise, 0, 0x1000); chip[0x1000] = 0x80;
        denise.RenderScanline(chip, 0);
        Assert.Equal(Green, denise.Frame[15]);
        Assert.Equal(Red, denise.Frame[16]);
    }

    [Fact]
    public void LaceDrawnOverAPendingRowCopiesItFirstSoTheOtherFieldKeepsThePicture()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 1, 0xF00);
        denise.WriteRegister(0x100, 0x1000); Plane(denise, 0, 0x1000); chip[0x1000] = 0x80;
        denise.RenderScanline(chip, 0); // non-interlaced: row 0 is drawn, row 1 waits for its copy
        Color(denise, 1, 0x00F);        // the next field is blue
        denise.WriteRegister(0x100, 0x1004); Plane(denise, 0, 0x1000);
        denise.RenderScanline(chip, 0, longField: true);
        Assert.Equal(Blue, denise.Frame[0]);   // the long field
        Assert.Equal(Red, denise.Frame[AmigaProfile.Width]); // the short field's row keeps the earlier picture
    }

    [Fact]
    public void OldHiresSaveStateRestoresWithTheHiresFetchWindow()
    {
        AmigaDenise source = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(source, 1, 0xF00);
        source.WriteRegister(0x100, 0x9000); source.WriteRegister(0x092, 0x3C); source.WriteRegister(0x094, 0xD4);
        Plane(source, 0, 0x1000); chip[0x1000] = 0x80;
        AmigaDeniseSnapshot now = source.Capture();
        uint[] pictureFrame = new uint[AmigaProfile.Width * AmigaProfile.PictureLines];
        // The state as the previous version wrote it: no fetch registers, so the record defaults (DDF $38/$D0) apply.
        AmigaDeniseSnapshot old = new(now.Colors, now.BitplanePointers, pictureFrame, now.Bplcon0, now.Bpl1Mod, now.Bpl2Mod);

        AmigaDenise restored = new();
        restored.Restore(old);
        restored.RenderScanline(chip, 0);
        Assert.Equal(Red, restored.Frame[0]);   // the first fetched pixel is at dot 0 as in HiRes $3C
        Assert.Equal(0xFF000000u, restored.Frame[1]); // COLOR00 (black here)
    }

    [Fact]
    public void SixPlaneDualPlayfieldUsesPlanesThreeToSix()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 0, 0x0FF); Color(denise, 4, 0xF00); Color(denise, 10, 0x00F); Color(denise, 12, 0x0F0);
        denise.WriteRegister(0x100, 0x6400); // six planes, DBLPF
        // Plane index 4 (plane 5) is PF1 value 4 on pixel 0; index 5 (plane 6) is PF2 value 4 on pixel 1; index 3 (plane 4) is PF2 value 2 on pixel 2.
        WritePlanes(denise, chip, 6, [16, 32, 8, 0]);
        denise.RenderScanline(chip, 0);
        Assert.Equal(Red, denise.Frame[0]);     // PF1 colour 4
        Assert.Equal(Green, denise.Frame[2]);   // PF2 colour 12
        Assert.Equal(Blue, denise.Frame[4]);    // PF2 colour 10
        Assert.Equal(0xFF00FFFFu, denise.Frame[6]); // neither: COLOR00
    }

    private static AmigaDenise Denise1Pixel(byte[] chip, ushort control)
    {
        AmigaDenise denise = new();
        Color(denise, 1, 0xF00);
        denise.WriteRegister(0x100, control);
        Plane(denise, 0, 0x1000); chip[0x1000] = 0x80;
        return denise;
    }

    // Pixel k of the picture takes its value from indices[k]: plane p gets bit p of each index, bit 7 is the first pixel.
    private static void WritePlanes(AmigaDenise denise, byte[] chip, int planes, int[] indices)
    {
        for (int plane = 0; plane < planes; plane++)
        {
            uint pointer = 0x1000u + (uint)plane * 0x100;
            Plane(denise, plane, pointer);
            byte data = 0;
            for (int pixel = 0; pixel < indices.Length; pixel++)
                if (((indices[pixel] >> plane) & 1) != 0) data |= (byte)(0x80 >> pixel);
            chip[pointer] = data;
        }
    }

    private static void Plane(AmigaDenise denise, int plane, uint pointer)
    {
        denise.WriteRegister((ushort)(0x0E0 + plane * 4), (ushort)(pointer >> 16));
        denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)pointer);
    }

    private static void Color(AmigaDenise denise, int index, ushort value) => denise.WriteRegister((ushort)(0x180 + index * 2), value);

    private static void Fill(byte[] chip, uint pointer, int count, byte value) => Array.Fill(chip, value, (int)pointer, count);

    private static AmigaMachine CreateMachine()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        return machine;
    }

    private static void WriteCustom(AmigaMachine machine, ushort register, ushort value) =>
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + register, value, M68kFunctionCode.SupervisorData);

    private static int ReadCustom(AmigaMachine machine, ushort register) =>
        machine.Bus.ReadWordBigEndian(AmigaBus.CustomStart + register, M68kFunctionCode.SupervisorData);
}
