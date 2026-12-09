using System.Text.Json;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaSpriteTests
{
    private const uint Red = 0xFFFF0000u, Green = 0xFF00FF00u, Yellow = 0xFFFFFF00u, Blue = 0xFF0000FFu, Background = 0xFF000000u;
    private const int Beam30 = 0x30, Beam2C = 0x2C;

    [Fact]
    public void ManuallyArmedSpriteIsDrawnOnEveryLineAtHStart()
    {
        AmigaDenise denise = new(); Color(denise, 19, 0x0F0);
        SetSprite(denise, 0, vstart: Beam30, vstop: 0x40, hstart: 0x90);
        WriteSpriteData(denise, 0, 0x8000, 0x8000); // value 3 at the leftmost pixel
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        RenderRow(denise, chip, Beam30 - Beam2C);
        // LoRes pixel HSTART - $80 is dots 32-33; only that pixel is the sprite's first.
        Assert.Equal(Green, Dot(denise, Beam30, 32));
        Assert.Equal(Green, Dot(denise, Beam30, 33));
        Assert.Equal(Background, Dot(denise, Beam30, 34));
        RenderRow(denise, chip, 0x90 - Beam2C);
        Assert.Equal(Green, Dot(denise, 0x90, 32)); // a hand-armed sprite is not limited to VSTART..VSTOP
    }

    [Fact]
    public void CtlWriteDisarmsAndDataWriteArmsAgain()
    {
        AmigaDenise denise = new(); Color(denise, 19, 0x0F0);
        SetSprite(denise, 0, vstart: Beam30, vstop: 0x40, hstart: 0x90);
        WriteSpriteData(denise, 0, 0x8000, 0x8000);
        RenderRow(denise, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.Equal(Green, Dot(denise, Beam30, 32));

        denise.WriteRegister(0x142, Ctl(Beam30, 0x40, 0x90)); // a CTL write alone disarms
        RenderRow(denise, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C + 1);
        Assert.Equal(Background, Dot(denise, Beam30 + 1, 32));

        denise.WriteRegister(0x144, 0x8000); // a DATA write arms it again (DATB kept)
        RenderRow(denise, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C + 2);
        Assert.Equal(Green, Dot(denise, Beam30 + 2, 32));
    }

    [Fact]
    public void LowerSpriteNumbersAreInFrontAndPairsUseTheirOwnColours()
    {
        AmigaDenise denise = new(); Color(denise, 17, 0xF00); Color(denise, 19, 0x0F0); Color(denise, 21, 0x00F);
        for (int sprite = 0; sprite < 3; sprite++) SetSprite(denise, sprite, Beam30, 0x40, 0x90);
        WriteSpriteData(denise, 0, 0x8000, 0x0000); // pair 0, value 1: colour 17
        WriteSpriteData(denise, 1, 0x8000, 0x8000); // pair 0, value 3: colour 19
        WriteSpriteData(denise, 2, 0x8000, 0x0000); // pair 1, value 1: colour 21
        RenderRow(denise, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.Equal(Red, Dot(denise, Beam30, 32));      // sprite 0 is in front of sprite 1

        denise.WriteRegister(0x144, 0); // sprite 0 transparent
        RenderRow(denise, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.Equal(Green, Dot(denise, Beam30, 32));    // sprite 1 is in front of pair 1

        denise.WriteRegister(0x14C, 0); denise.WriteRegister(0x14E, 0); // sprite 1 transparent too
        RenderRow(denise, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.Equal(Blue, Dot(denise, Beam30, 32));     // pair 1, value 1: colour 21
    }

    [Fact]
    public void AttachedPairCombinesTheOddSpriteAboveTheEvenOne()
    {
        AmigaDenise denise = new(); Color(denise, 25, 0xFF0);
        SetSprite(denise, 0, Beam30, 0x40, 0x90);
        SetSprite(denise, 1, Beam30, 0x40, 0x90, attached: true);
        WriteSpriteData(denise, 0, 0x8000, 0x0000); // even: value 1
        WriteSpriteData(denise, 1, 0x0000, 0x8000); // odd: value 2, so 2 * 4 + 1 = 9 and colour 16 + 9 = 25
        RenderRow(denise, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.Equal(Yellow, Dot(denise, Beam30, 32));
    }

    [Fact]
    public void PlayfieldPriorityDecidesWhetherASpriteIsInFront()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        Color(denise, 1, 0x00F); Color(denise, 17, 0x0F0);
        chip[0x1000] = 0x80; // plane 1, pixel 0: playfield value 1
        denise.WriteRegister(0x100, 0x1000);
        SetSprite(denise, 0, Beam30, 0x40, 0x80);
        WriteSpriteData(denise, 0, 0x8000, 0x0000);
        RenderPlayfieldRow(denise, chip, Beam30 - Beam2C);
        Assert.Equal(Blue, Dot(denise, Beam30, 0)); // PF2P 0: pair 0 is behind the playfield

        denise.WriteRegister(0x104, 0x0008); // PF2P 1: pair 0 in front
        RenderPlayfieldRow(denise, chip, Beam30 - Beam2C);
        Assert.Equal(Green, Dot(denise, Beam30, 0));
    }

    [Fact]
    public void SpriteIsClippedByTheDisplayWindow()
    {
        AmigaDenise denise = new(); Color(denise, 19, 0x0F0);
        denise.WriteRegister(0x08E, 0x2C91); // the window starts at dot 32, LoRes pixel 16
        SetSprite(denise, 0, Beam30, 0x40, 0x88); // LoRes pixels 8-23, dots 16-47
        WriteSpriteData(denise, 0, 0xFFFF, 0xFFFF);
        RenderRow(denise, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.Equal(Background, Dot(denise, Beam30, 31));
        Assert.Equal(Green, Dot(denise, Beam30, 32));
        Assert.Equal(Green, Dot(denise, Beam30, 47));
        Assert.Equal(Background, Dot(denise, Beam30, 48));
    }

    [Fact]
    public void DmaListFetchesEachSpriteAndReusesThePointer()
    {
        AmigaDenise denise = new(); Color(denise, 19, 0x0F0);
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        // Sprite 0 at $2000: an entry for lines $30-$32, its VSTOP at $33 reads the next entry at $2010 (reuse), and the list
        // ends with POS=CTL=0 at $201C.
        PutWord(chip, 0x2000, Pos(Beam30, 0x90)); PutWord(chip, 0x2002, Ctl(Beam30, 0x33, 0x90));
        for (uint line = 0; line < 3; line++) { PutWord(chip, 0x2004 + line * 4, 0x8000); PutWord(chip, 0x2006 + line * 4, 0x8000); }
        PutWord(chip, 0x2010, Pos(0x40, 0xA0)); PutWord(chip, 0x2012, Ctl(0x40, 0x42, 0xA0));
        PutWord(chip, 0x2014, 0x8000); PutWord(chip, 0x2016, 0x8000); PutWord(chip, 0x2018, 0x8000); PutWord(chip, 0x201A, 0x8000);
        denise.WriteRegister(0x120, 0); denise.WriteRegister(0x122, 0x2000);

        RunBeams(denise, chip, 0x19, 0x45);
        Assert.Equal(Green, Dot(denise, Beam30, 32));
        Assert.Equal(Green, Dot(denise, 0x32, 32));
        Assert.Equal(Background, Dot(denise, 0x33, 32)); // the fetch at VSTOP moved the sprite on
        Assert.Equal(Green, Dot(denise, 0x40, 64));
        Assert.Equal(Green, Dot(denise, 0x41, 64));
        Assert.Equal(Background, Dot(denise, 0x42, 64)); // the list ended
        Assert.Equal(0x201Cu + 4, denise.Capture().Sprites!.Pointers[0]);

        denise.WriteRegister(0x122, 0x2000); // the next frame: the CPU rewrites SPRxPT, as Kickstart's Copper list does
        RunBeams(denise, chip, 0x19, 0x33);
        Assert.Equal(Green, Dot(denise, Beam30, 32));
    }

    [Fact]
    public void ZeroPositionAndControlEndsTheListAndDisarms()
    {
        AmigaDenise denise = new(); Color(denise, 19, 0x0F0);
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        PutWord(chip, 0x2000, Pos(Beam30, 0x90)); PutWord(chip, 0x2002, Ctl(Beam30, 0x31, 0x90));
        PutWord(chip, 0x2004, 0x8000); PutWord(chip, 0x2006, 0x8000);
        // $2008 holds POS=CTL=0: the list ends when VSTOP ($31) reads it.
        denise.WriteRegister(0x120, 0); denise.WriteRegister(0x122, 0x2000);
        RunBeams(denise, chip, 0x19, 0x31);
        Assert.Equal(Green, Dot(denise, Beam30, 32));
        Assert.Equal(Background, Dot(denise, 0x31, 32));
        Assert.Equal(0x200Cu, denise.Capture().Sprites!.Pointers[0]);
    }

    [Fact]
    public void ArmedSpriteWithNoPlaneEnabledCollidesWithEverything()
    {
        AmigaDenise denise = new(); Color(denise, 19, 0x0F0);
        SetSprite(denise, 0, Beam30, 0x40, 0x90);
        WriteSpriteData(denise, 0, 0x8000, 0x8000);
        RenderRow(denise, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        // CLXCON 0: every plane group matches, so pair 0 hits both groups (bits 1 and 5) and the playfield hits itself (bit 0).
        Assert.Equal(0x8023, Clxdat(denise));
    }

    [Fact]
    public void CollisionNeedsTheEnabledPlaneToMatch()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x098, 0x0041); // plane 1 enabled, match 1
        denise.WriteRegister(0x100, 0x1000);
        SetSprite(denise, 0, Beam30, 0x40, 0x80); // LoRes pixel 0, where plane 1 has its one bit
        WriteSpriteData(denise, 0, 0x8000, 0x8000);
        RenderPlayfieldRow(denise, chip, Beam30 - Beam2C);
        Assert.Equal(0x8020, Clxdat(denise)); // plane 1 is 0 under the sprite: no odd-plane hit; the even planes are not enabled
        chip[0x1000] = 0x80;                  // plane 1 is 1 under the sprite
        RenderPlayfieldRow(denise, chip, Beam30 - Beam2C);
        Assert.Equal(0x8023, Clxdat(denise)); // odd planes hit with pair 0, and the playfield hits itself
    }

    [Fact]
    public void HiresSpriteCollisionSamplesBothDotsUnderTheSpritePixel()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, 0x9000); // HiRes, one bitplane
        denise.WriteRegister(0x098, 0x0041); // collide with odd playfield value 1
        denise.WriteRegister(0x0E0, 0); denise.WriteRegister(0x0E2, 0x1000);
        SetSprite(denise, 0, Beam30, 0x40, 0x90); // LoRes sprite pixel spans HiRes dots 32 and 33
        WriteSpriteData(denise, 0, 0x8000, 0x8000);
        chip[0x1000 + 6] = 0x40; // only the second HiRes dot (33) under the sprite has plane value 1

        denise.RenderScanline(chip, Beam30 - Beam2C, bitplaneDma: true, longField: true, spriteDma: true);

        Assert.NotEqual(0, Clxdat(denise) & 0x0002);
    }

    [Fact]
    public void SpriteAndPlayfieldCollisionsAreClippedToTheHorizontalWindow()
    {
        AmigaDenise denise = new(); byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, 0x2000); // LoRes, two bitplanes
        denise.WriteRegister(0x098, 0x00C3); // match value 3 using plane 1 and plane 2
        denise.WriteRegister(0x08E, 0x2C82); denise.WriteRegister(0x090, 0xF4C1); // window begins at dot 2
        denise.WriteRegister(0x0E0, 0); denise.WriteRegister(0x0E2, 0x1000);
        denise.WriteRegister(0x0E4, 0); denise.WriteRegister(0x0E6, 0x1100);
        chip[0x1000] = 0x80; chip[0x1100] = 0x80; // value 3 only at the first pixel, outside the window
        SetSprite(denise, 0, Beam30, 0x40, 0x80); SetSprite(denise, 2, Beam30, 0x40, 0x80);
        WriteSpriteData(denise, 0, 0x8000, 0x8000); WriteSpriteData(denise, 2, 0x8000, 0x8000);

        denise.RenderScanline(chip, Beam30 - Beam2C, bitplaneDma: true, longField: true, spriteDma: true);

        Assert.Equal(0, Clxdat(denise) & 0x0223); // playfield, sprite-playfield and sprite-sprite all miss outside DIW
        denise.WriteRegister(0x08E, 0x2C81); // include dot 0; the same collisions now occur
        denise.WriteRegister(0x0E2, 0x1000); denise.WriteRegister(0x0E6, 0x1100);
        denise.RenderScanline(chip, Beam30 - Beam2C, bitplaneDma: true, longField: true, spriteDma: true);
        Assert.Equal(0x0223, Clxdat(denise) & 0x0223);
    }

    [Fact]
    public void SpritePairsCollideOnlyWhenTheirOddSpriteIsIncluded()
    {
        AmigaDenise both = new();
        SetSprite(both, 0, Beam30, 0x40, 0x90); SetSprite(both, 2, Beam30, 0x40, 0x90);
        WriteSpriteData(both, 0, 0x8000, 0x8000); WriteSpriteData(both, 2, 0x8000, 0x8000);
        RenderRow(both, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.NotEqual(0, Clxdat(both) & 0x0200); // pairs 0 and 1: bit 9

        AmigaDenise odd = new();
        SetSprite(odd, 1, Beam30, 0x40, 0x90); SetSprite(odd, 2, Beam30, 0x40, 0x90);
        WriteSpriteData(odd, 1, 0x8000, 0x8000); WriteSpriteData(odd, 2, 0x8000, 0x8000);
        RenderRow(odd, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.Equal(0, Clxdat(odd) & 0x0200); // sprite 1 counts for pair 0 only when CLXCON includes it (bit 12)
        odd.WriteRegister(0x098, 0x1000);
        RenderRow(odd, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.NotEqual(0, Clxdat(odd) & 0x0200);
    }

    [Fact]
    public void ClxdatReadsWithBit15SetAndClearsOnRead()
    {
        AmigaDenise denise = new(); AmigaCustomChips custom = new(denise);
        SetSprite(denise, 0, Beam30, 0x40, 0x90);
        WriteSpriteData(denise, 0, 0x8000, 0x8000);
        RenderRow(denise, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.Equal(0x8023, custom.ReadRegister(0x00E)); // read through the custom chips
        Assert.Equal(0x8000, custom.ReadRegister(0x00E)); // cleared by the first read
    }

    [Fact]
    public void SpriteStateSurvivesASnapshot()
    {
        AmigaDenise denise = new(); Color(denise, 19, 0x0F0);
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        PutWord(chip, 0x2000, Pos(Beam30, 0x90)); PutWord(chip, 0x2002, Ctl(Beam30, 0x40, 0x90));
        PutWord(chip, 0x2004, 0x8000); PutWord(chip, 0x2006, 0x8000);
        denise.WriteRegister(0x120, 0); denise.WriteRegister(0x122, 0x2000);
        RunBeams(denise, chip, 0x19, 0x31);
        denise.WriteRegister(0x098, 0x0041);
        AmigaDeniseSnapshot snapshot = denise.Capture();
        JsonNode json = JsonSerializer.SerializeToNode(snapshot)!;

        AmigaDenise restored = new();
        restored.Restore(JsonSerializer.Deserialize<AmigaDeniseSnapshot>(json.ToJsonString())!);
        Assert.Equal(snapshot.Sprites!.Pointers, restored.Capture().Sprites!.Pointers);
        Assert.Equal(snapshot.Sprites.Clxcon, restored.Capture().Sprites!.Clxcon);
        RunBeams(denise, chip, 0x32, 0x40); RunBeams(restored, chip, 0x32, 0x40);
        Assert.True(denise.Frame.SequenceEqual(restored.Frame));
    }

    [Fact]
    public void SaveStateFromBeforeTheSpritesLoadsWithSpritesOff()
    {
        AmigaDenise source = new(); Color(source, 19, 0x0F0);
        SetSprite(source, 0, Beam30, 0x40, 0x90); WriteSpriteData(source, 0, 0x8000, 0x8000);
        JsonObject json = (JsonObject)JsonNode.Parse(JsonSerializer.Serialize(source.Capture()))!;
        json.Remove("Sprites");
        AmigaDeniseSnapshot loaded = JsonSerializer.Deserialize<AmigaDeniseSnapshot>(json.ToJsonString())!;

        AmigaDenise restored = new(); restored.Restore(loaded);
        RenderRow(restored, new byte[AmigaProfile.ChipRamBytes], Beam30 - Beam2C);
        Assert.Equal(Background, Dot(restored, Beam30, 32));
        // Only the sprite bits: CLXCON 0 makes the playfield bit 0 set on any picture line, sprites or not.
        Assert.Equal(0, restored.ReadClxdat() & 0x7FFE);
    }

    [Fact]
    public void DmaAdvancesTheSpritePointerRegister()
    {
        AmigaDenise denise = new(); Color(denise, 19, 0x0F0);
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        PutWord(chip, 0x2000, Pos(Beam30, 0x90)); PutWord(chip, 0x2002, Ctl(Beam30, 0x40, 0x90));
        denise.WriteRegister(0x120, 0); denise.WriteRegister(0x122, 0x2000);
        RunBeams(denise, chip, 0x19, 0x32); // POS and CTL at $2000, then DATA and DATB of lines $30-$32
        Assert.Equal(0x2000u + 4 + 12, denise.Capture().Sprites!.Pointers[0]); // SPRxPT itself is the DMA pointer
    }

    [Fact]
    public void SpritePointerWrittenMidFrameIsFetchedOnTheNextLine()
    {
        AmigaDenise denise = new(); Color(denise, 19, 0x0F0);
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        PutWord(chip, 0x2000, Pos(Beam30, 0x90)); PutWord(chip, 0x2002, Ctl(Beam30, 0x40, 0x90));
        PutWord(chip, 0x3000, 0x8000); PutWord(chip, 0x3002, 0x8000); // the new DATA and DATB: value 3 at pixel 0
        denise.WriteRegister(0x120, 0); denise.WriteRegister(0x122, 0x2000);
        RunBeams(denise, chip, 0x19, 0x30); // line $30 reads zero words at $2004 (transparent)
        Assert.Equal(Background, Dot(denise, Beam30, 32));
        denise.WriteRegister(0x122, 0x3000); // the Copper moves the list mid-frame
        RunBeams(denise, chip, 0x31, 0x31);
        Assert.Equal(Green, Dot(denise, 0x31, 32));
    }

    [Fact]
    public void NothingIsFetchedOnLinesBeforeLine25()
    {
        AmigaDenise denise = new(); Color(denise, 19, 0x0F0);
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        // The sprite is still in its list at the end of the frame: VSTOP $1F0 is past the last line.
        PutWord(chip, 0x2000, Pos(Beam30, 0x90)); PutWord(chip, 0x2002, Ctl(Beam30, 0x1F0, 0x90));
        denise.WriteRegister(0x120, 0); denise.WriteRegister(0x122, 0x2000);
        RunBeams(denise, chip, 0x19, 0x40);
        uint pointer = denise.Capture().Sprites!.Pointers[0];
        RunBeams(denise, chip, 0x00, 0x18); // lines 0-24 of the next frame: no DMA
        Assert.Equal(pointer, denise.Capture().Sprites!.Pointers[0]);
    }

    [Fact]
    public void HamSpriteIsHiddenOnlyOverANonZeroPlaneValueWithPf2pZero()
    {
        AmigaDenise denise = new(); Color(denise, 1, 0x00F); Color(denise, 19, 0x0F0);
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        chip[0x1000] = 0x40; // plane 1: pixel 0 is 0, pixel 1 is 1
        denise.WriteRegister(0x100, 0x5800); // HAM, five planes; BPLCON2 PF2P is 0
        SetSprite(denise, 0, Beam30, 0x40, 0x80);
        WriteSpriteData(denise, 0, 0xC000, 0xC000); // pixels 0 and 1: value 3
        denise.WriteRegister(0x0E0, 0); denise.WriteRegister(0x0E2, 0x1000);
        denise.RenderScanline(chip, Beam30 - Beam2C, true, true, spriteDma: true);
        Assert.Equal(Green, Dot(denise, Beam30, 0)); // the background is not playfield: the sprite is in front
        Assert.Equal(Blue, Dot(denise, Beam30, 2));  // playfield value 1 is in front of pair 0
    }

    private static void Color(AmigaDenise denise, int index, ushort rgb12) => denise.WriteRegister((ushort)(0x180 + index * 2), rgb12);

    // POS holds VSTART bits 7-0 and HSTART bits 8-1; CTL holds VSTOP bits 7-0, VSTART8, VSTOP8, HSTART0 and ATT.
    private static ushort Pos(int vstart, int hstart) => (ushort)(((vstart & 0xFF) << 8) | ((hstart >> 1) & 0xFF));
    private static ushort Ctl(int vstart, int vstop, int hstart, bool attached = false) =>
        (ushort)(((vstop & 0xFF) << 8) | (((vstart >> 8) & 1) << 2) | (((vstop >> 8) & 1) << 1) | (hstart & 1) | (attached ? 0x80 : 0));

    private static void SetSprite(AmigaDenise denise, int sprite, int vstart, int vstop, int hstart, bool attached = false)
    {
        denise.WriteRegister((ushort)(0x140 + 8 * sprite), Pos(vstart, hstart));
        denise.WriteRegister((ushort)(0x142 + 8 * sprite), Ctl(vstart, vstop, hstart, attached));
    }

    private static void WriteSpriteData(AmigaDenise denise, int sprite, ushort dataA, ushort dataB)
    {
        denise.WriteRegister((ushort)(0x146 + 8 * sprite), dataB);
        denise.WriteRegister((ushort)(0x144 + 8 * sprite), dataA); // the DATA write arms the sprite
    }

    private static void PutWord(byte[] chip, uint address, ushort value)
    {
        chip[address] = (byte)(value >> 8);
        chip[address + 1] = (byte)value;
    }

    // A row (beam minus $2C) with the sprite DMA on and no bitplanes.
    private static void RenderRow(AmigaDenise denise, byte[] chip, int row) => denise.RenderScanline(chip, row, false, true, spriteDma: true);

    // A row with one bitplane at $1000. The pointer is set again first: a rendered row advances it.
    private static void RenderPlayfieldRow(AmigaDenise denise, byte[] chip, int row)
    {
        denise.WriteRegister(0x0E0, 0); denise.WriteRegister(0x0E2, 0x1000);
        denise.RenderScanline(chip, row, true, true, spriteDma: true);
    }

    private static void RunBeams(AmigaDenise denise, byte[] chip, int fromBeam, int toBeam)
    {
        for (int beam = fromBeam; beam <= toBeam; beam++) denise.RenderScanline(chip, beam - Beam2C, false, true, spriteDma: true);
    }

    private static uint Dot(AmigaDenise denise, int beam, int dot) => denise.Frame[2 * (beam - Beam2C) * AmigaProfile.Width + dot];

    private static int Clxdat(AmigaDenise denise) => denise.ReadClxdat();
}
