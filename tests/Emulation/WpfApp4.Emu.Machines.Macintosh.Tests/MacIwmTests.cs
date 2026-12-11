namespace WpfApp4.Emu.Machines.Macintosh.Tests;

/// <summary>IWM state lines, mode and status registers (no ROM). Behaviour: MAME iwm.cpp (secondary source); the Plus ROM init loop confirms the status bit 5 use.</summary>
public sealed class MacIwmTests
{
    private const int CA0 = 0, LSTRB = 6, EnableOff = 8, EnableOn = 9, Drive1 = 10, Drive2 = 11, Q6Off = 12, Q6On = 13, Q7Off = 14, Q7On = 15;

    private static byte Status(MacIwm iwm) { iwm.Read(Q6On); return iwm.Read(Q7Off); }
    private static void WriteMode(MacIwm iwm, byte mode) { iwm.Read(Q6On); iwm.Write(Q7On, mode); iwm.Read(Q7Off); }

    [Fact]
    public void Reset_status_reads_enable_clear_mode_zero_and_sense_high_without_a_drive()
        => Assert.Equal(0x80, Status(new MacIwm()));

    [Fact]
    public void Mode_write_shows_in_the_low_five_status_bits_only_when_not_enabled()
    {
        MacIwm iwm = new();
        WriteMode(iwm, 0xFF);
        Assert.Equal(0x80 | 0x1F, Status(iwm));
        Assert.Equal(0x1F, iwm.Mode);
    }

    [Fact]
    public void Enable_sets_status_bit_5_and_a_write_while_enabled_does_not_change_the_mode()
    {
        MacIwm iwm = new();
        WriteMode(iwm, 0x0F);
        iwm.Read(EnableOn);
        Assert.Equal(0x20 | 0x0F, Status(iwm) & 0x7F); // bit 7 is now the drive answer (DIR reads low)
        iwm.Read(Q6On); iwm.Write(Q7On, 0x00);
        Assert.Equal(0x0F, iwm.Mode);
    }

    [Fact]
    public void Disable_with_mode_bit_2_clears_enable_status_at_once()
    {
        MacIwm iwm = new();
        WriteMode(iwm, 0x04);
        iwm.Read(EnableOn); iwm.Read(EnableOff);
        Assert.Equal(0, Status(iwm) & 0x20);
    }

    [Fact]
    public void Disable_without_mode_bit_2_keeps_enable_status_for_8388608_cycles()
    {
        MacIwm iwm = new();
        iwm.Read(EnableOn); iwm.Read(EnableOff);
        Assert.Equal(0x20, Status(iwm) & 0x20);
        iwm.Advance(8_388_607);
        Assert.Equal(0x20, Status(iwm) & 0x20);
        iwm.Advance(1);
        Assert.Equal(0, Status(iwm) & 0x20);
    }

    [Fact]
    public void Enable_again_during_the_delay_cancels_the_switch_off()
    {
        MacIwm iwm = new();
        iwm.Read(EnableOn); iwm.Read(EnableOff); iwm.Advance(1000);
        iwm.Read(EnableOn); iwm.Advance(9_000_000);
        Assert.Equal(0x20, Status(iwm) & 0x20);
    }

    [Fact]
    public void Write_handshake_register_reads_bf_and_idle_data_register_reads_ff()
    {
        MacIwm iwm = new();
        iwm.Read(Q6Off); iwm.Read(Q7On);
        Assert.Equal(0xBF, iwm.Read(Q6Off)); // Q6=0 Q7=1: write handshake
        iwm.Read(Q7Off);
        Assert.Equal(0xFF, iwm.Read(Q6Off)); // idle: data register reads $FF
    }

    [Fact]
    public void State_lines_are_tracked_in_pairs_and_the_drive_select_follows_line_a()
    {
        MacIwm iwm = new();
        iwm.Read(CA0 + 1); iwm.Read(LSTRB + 1); iwm.Read(Drive2);
        Assert.Equal(0b1001, iwm.Phases); Assert.True(iwm.SecondDriveSelected);
        iwm.Read(CA0); iwm.Read(Drive1);
        Assert.Equal(0b1000, iwm.Phases); Assert.False(iwm.SecondDriveSelected);
    }

    [Fact]
    public void Snapshot_restores_lines_mode_and_the_pending_switch_off()
    {
        MacIwm iwm = new();
        WriteMode(iwm, 0x0A); iwm.Read(EnableOn); iwm.Read(EnableOff); iwm.Advance(5000); iwm.Read(CA0 + 1);
        MacIwmSnapshot saved = iwm.Capture();
        MacIwm other = new(); other.Restore(saved);
        Assert.Equal(iwm.Mode, other.Mode); Assert.Equal(iwm.Phases, other.Phases);
        other.Advance(8_388_608 - 5000);
        Assert.Equal(0, Status(other) & 0x20);
    }

    [Fact]
    public void Bus_decodes_iwm_lines_at_odd_addresses_from_DFE1FF()
    {
        byte[] rom = new byte[64 * 1024];
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], rom);
        machine.Bus.Read(MacintoshBus.IwmBase + 9 * 0x200); // enable on
        Assert.True(machine.Iwm.Enabled);
        Assert.Equal(0xFF, machine.Bus.Read(MacintoshBus.IwmBase + 8 * 0x200 - 1)); // even address and outside the lines: bus idle
    }

    [Fact]
    public void Plus_rom_passes_iwm_init_and_leaves_the_status_wait_loop()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../roms/macintosh/mac-plus.rom"));
        if (!File.Exists(path)) return; // local ROMs are never in the repository
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All.First(p => p.Id == "mac-plus"), File.ReadAllBytes(path));
        for (int i = 0; i < 120; i++) machine.AdvanceFrame();
        Assert.NotEqual(0x40010Cu, ((WpfApp4.Emu.Cpu.M68000.Cpu68000)machine.Machine.Cpu).ProgramCounter);
    }

    [Fact]
    public void Plus_rom_shows_a_desktop_pattern_not_a_black_screen_after_boot()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../roms/macintosh/mac-plus.rom"));
        if (!File.Exists(path)) return; // local ROMs are never in the repository
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All.First(p => p.Id == "mac-plus"), File.ReadAllBytes(path));
        for (int i = 0; i < 520; i++) machine.AdvanceFrame();
        uint[] pixels = new uint[MacVideoAudio.Width * MacVideoAudio.Height];
        machine.CopyFrameTo(pixels);
        int black = pixels.Count(p => p == 0xFF000000);
        Assert.InRange(black, pixels.Length / 10, pixels.Length * 9 / 10);
    }

    [Fact]
    public void Original_mac_mirrors_ram_at_600000_regardless_of_overlay_but_plus_does_not()
    {
        // MAME mac128.cpp: 128K/512K map 0x600000-0x6fffff to RAM (the ROM RAM test uses it); the Plus map has no such range.
        MacintoshMachine original = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        Assert.True(original.Bus.Overlay);
        original.Bus.Write(0x0060_0010, 0x5A);
        Assert.Equal(0x5A, original.Bus.Read(0x0060_0010));
        Assert.Equal(0x5A, original.Bus.Read(0x0062_0010)); // mirrored through the 128 KiB of RAM
        original.Bus.SetOverlay(false);
        Assert.Equal(0x5A, original.Bus.Read(0x0000_0010));
        original.Bus.Write(0x0000_0020, 0xA5);
        Assert.Equal(0xA5, original.Bus.Read(0x0060_0020));

        MacintoshMachine plus = MacintoshMachine.Create(MacintoshProfile.All.First(p => p.Id == "mac-plus"), new byte[128 * 1024]);
        plus.Bus.Write(0x0060_0010, 0x5A);
        Assert.Equal(0xFF, plus.Bus.Read(0x0060_0010));
    }

    [Theory]
    [InlineData("mac-128k")]
    [InlineData("mac-512k")]
    public void Original_roms_pass_the_startup_tests_and_do_not_end_in_the_sad_mac_loop(string id)
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../roms/macintosh", id + ".rom"));
        if (!File.Exists(path)) return; // local ROMs are never in the repository
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All.First(p => p.Id == id), File.ReadAllBytes(path));
        var cpu = (WpfApp4.Emu.Cpu.M68000.Cpu68000)machine.Machine.Cpu;
        for (int i = 0; i < 600; i++) machine.AdvanceFrame();
        Assert.False(cpu.ProgramCounter is >= 0x40016C and <= 0x400178, $"Sad Mac loop at {cpu.ProgramCounter:X6}");
        Assert.False(machine.Bus.Overlay);
    }
}
