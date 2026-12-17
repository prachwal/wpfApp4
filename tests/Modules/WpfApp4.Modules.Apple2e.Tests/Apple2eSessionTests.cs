using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Modules.Apple2e.Services;
using Xunit;

namespace WpfApp4.Modules.Apple2e.Tests;

public sealed class Apple2eSessionTests
{
    [Fact]
    public void Profiles_SwitchCardsAndSelectExpectedHardware()
    {
        using var session = new Apple2eEmulatorSession();

        Assert.Equal("apple2e-enhanced", session.SelectedProfileId);
        Assert.True(session.HasDisk2Card);
        Assert.False(session.HasMockingboardCard);

        Assert.True(session.SelectProfile("apple2e-gaming"));
        Assert.Equal("apple2e-gaming", session.SelectedProfileId);
        Assert.True(session.HasMockingboardCard);
        Assert.True(session.HasJoyportCard);
        Assert.True(session.HasDisk2Card);

        Assert.True(session.SelectProfile("apple2e-prodos"));
        Assert.Equal("apple2e-prodos", session.SelectedProfileId);
        Assert.True(session.HasSuperSerialCard);
        Assert.True(session.HasMemoryExpansionCard);
        Assert.True(session.HasClockCard);
        Assert.True(session.HasDisk2Card);
        Assert.True(session.HasProDosHardDiskCard);
    }

    [Fact]
    public void EightyColumnSwitch_ResizesFrameTo560x384AndRendersMainAndAuxText()
    {
        using var session = new Apple2eEmulatorSession();

        Assert.Equal(280, session.FrameWidth);
        Assert.Equal(192, session.FrameHeight);

        // Enable 80COL ($C00D) and 80STORE ($C001)
        session.WriteMemory(0xC00D, [0x00]);
        session.WriteMemory(0xC001, [0x00]);

        Assert.Equal(560, session.FrameWidth);
        Assert.Equal(384, session.FrameHeight);

        // Write 'B' to Main $0400 (col 1) and 'A' to Aux $0400 (col 0)
        session.WriteMemory(0xC054, [0x00]); // PAGE2 off -> Main
        session.WriteMemory(0x0400, [0xC2]); // 'B'
        session.WriteMemory(0xC055, [0x00]); // PAGE2 on -> Aux (via 80STORE)
        session.WriteMemory(0x0400, [0xC1]); // 'A'

        string screen = session.ReadScreenText();
        Assert.StartsWith("AB", screen, StringComparison.Ordinal);

        uint[] frame = new uint[560 * 384];
        long version = -1;
        Assert.True(session.TryRender(ref version, frame));
        Assert.Contains(frame, px => px != 0xFF17191C);
    }

    [Fact]
    public void DoubleHiResAndDoubleLoRes_RenderAt560x384()
    {
        using var session = new Apple2eEmulatorSession();

        // Enable 80COL ($C00D), HIRES ($C057), TXTCLR ($C050), DHIRES ($C05E), 80STORE ($C001)
        session.WriteMemory(0xC00D, [0x00]);
        session.WriteMemory(0xC001, [0x00]);
        session.WriteMemory(0xC050, [0x00]);
        session.WriteMemory(0xC057, [0x00]);
        session.WriteMemory(0xC05E, [0x00]);

        // Aux $2000 = 0x7F (7 white pixels)
        session.WriteMemory(0xC055, [0x00]);
        session.WriteMemory(0x2000, [0x7F]);
        session.WriteMemory(0xC054, [0x00]);
        session.WriteMemory(0x2000, [0x00]);

        uint[] frame = new uint[560 * 384];
        long version = -1;
        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(0xFFFFFFFFu, frame[0]);
        Assert.Equal(0xFF000000u, frame[7]);

        // Switch to Double Lo-Res (HIRES off $C056)
        session.WriteMemory(0xC056, [0x00]);
        session.WriteMemory(0xC055, [0x00]);
        session.WriteMemory(0x0400, [0x11]); // Red
        version = -1;
        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(0xFFDD0033u, frame[0]);
    }

    [Fact]
    public void AltCharSetAndExpansionCards_WorkInApple2eSession()
    {
        using var session = new Apple2eEmulatorSession();

        // Toggle ALTCHARSET ($C00F / $C00E) and verify 40-col render succeeds
        session.WriteMemory(0xC00F, [0x00]);
        session.WriteMemory(0x0400, [0x41]); // MouseText / Alternate set
        uint[] frame = new uint[280 * 192];
        long version = -1;
        Assert.True(session.TryRender(ref version, frame));
        session.WriteMemory(0xC00E, [0x00]);

        // Assign Z-80, Mockingboard, Joyport, ProDOS HDD into slots
        Assert.True(session.AssignCardToSlot(4, Apple2eExpansions.MockingboardId));
        Assert.True(session.HasMockingboardCard);
        Assert.True(session.AssignCardToSlot(5, Apple2eExpansions.Z80Id));
        Assert.True(session.HasZ80Card);
        Assert.True(session.AssignCardToSlot(3, Apple2eExpansions.JoyportId));
        Assert.True(session.HasJoyportCard);
        Assert.True(session.AssignCardToSlot(7, Apple2eExpansions.ProDosHddId));
        Assert.True(session.HasProDosHardDiskCard);

        session.SetJoyportState(1, true, false, false, true, true);
        session.SetPaddle(0, 64);
        session.SetGameButton(0, true);

        // Clear slot 5
        Assert.True(session.AssignCardToSlot(5, null));
        Assert.False(session.HasZ80Card);
        Assert.Null(session.GetSlotCardId(5));
    }
}
