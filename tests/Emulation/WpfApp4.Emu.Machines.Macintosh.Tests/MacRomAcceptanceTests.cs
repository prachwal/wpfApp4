using System.Globalization;

namespace WpfApp4.Emu.Machines.Macintosh.Tests;

/// <summary>Local ROM runs (skipped without the ROM, which is never in the repository): the clock, parameter RAM and sound as the real firmware uses them.</summary>
public sealed class MacRomAcceptanceTests
{
    private static MacintoshMachine? PlusWithRom(uint? clockSeconds = null)
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../roms/macintosh/mac-plus.rom"));
        return File.Exists(path) ? MacintoshMachine.Create(MacintoshProfile.All.First(p => p.Id == "mac-plus"), File.ReadAllBytes(path), clockSeconds) : null;
    }

    private static uint ReadLong(MacintoshMachine machine, uint address) =>
        (uint)((machine.Bus.Ram[address] << 24) | (machine.Bus.Ram[address + 1] << 16) | (machine.Bus.Ram[address + 2] << 8) | machine.Bus.Ram[address + 3]);

    [Fact]
    public void Clock_seconds_count_from_1904_in_wall_clock_time()
    {
        Assert.Equal(0u, MacRtc.SecondsSince1904(new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)));
        Assert.Equal(2_082_844_800u, MacRtc.SecondsSince1904(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Unspecified))); // the classic Mac-to-Unix epoch gap
        Assert.Equal(0u, MacRtc.SecondsSince1904(new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Unspecified))); // before the epoch: clamped
    }

    [Fact]
    public void Plus_rom_with_a_dead_battery_writes_the_default_parameter_ram_and_starts_the_clock_at_1904()
    {
        if (PlusWithRom() is not { } machine) return;
        for (int i = 0; i < 700; i++) machine.AdvanceFrame(); // the ROM needs about 8 s of emulated time (memory test) before the disk icon

        // An empty parameter RAM is invalid (no $A8 first byte), so the ROM writes its defaults and zeroes the clock.
        Assert.Equal(MacRtc.DefaultPram.ToArray(), machine.Rtc.Pram.Span[..20].ToArray());
        Assert.Equal(MacRtc.DefaultPram.ToArray(), machine.Bus.Ram.AsSpan(0x1F8, 20).ToArray()); // the System's copy (SysParam, $01F8) has the same bytes
        Assert.True(machine.Rtc.WriteProtected); // the ROM locks it again after writing
        Assert.InRange(ReadLong(machine, 0x20C), 1u, 12u); // Time ($020C): seconds since 1904, counted from the clock the ROM just set
    }

    [Fact]
    public void Plus_rom_with_a_working_battery_keeps_the_clock_and_the_parameter_ram()
    {
        uint clock = MacRtc.SecondsSince1904(new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Unspecified));
        if (PlusWithRom(clock) is not { } machine) return;
        for (int i = 0; i < 700; i++) machine.AdvanceFrame();

        Assert.InRange(ReadLong(machine, 0x20C), clock, clock + 12); // the ROM read our clock into Time
        Assert.InRange(machine.Rtc.Seconds, clock + 10, clock + 13); // 700 frames = 11.7 s of emulated time
        Assert.Equal(MacRtc.DefaultPram.ToArray(), machine.Bus.Ram.AsSpan(0x1F8, 20).ToArray());
    }

    [Fact]
    public void Plus_rom_plays_one_steady_chime_with_the_sound_enabled_only_while_it_sounds()
    {
        if (PlusWithRom() is not { } machine) return;
        short[] buffer = new short[MacVideoAudio.SamplesPerFrame];
        int firstSounding = -1, lastSounding = -1, soundingFrames = 0;
        for (int frame = 0; frame < 400; frame++)
        {
            machine.AdvanceFrame();
            Assert.Equal(MacVideoAudio.SamplesPerFrame, machine.VideoAudio.ReadSamples(buffer));
            if (machine.SoundMuted)
            {
                Assert.All(buffer, sample => Assert.Equal(0, sample)); // muted: silence, whatever the RAM test leaves in the buffer
                continue;
            }
            if (firstSounding < 0) firstSounding = frame;
            lastSounding = frame; soundingFrames++;
            int crossings = 0;
            for (int i = 1; i < buffer.Length; i++) if ((buffer[i - 1] < 0) != (buffer[i] < 0)) crossings++;
            // about 10 periods in 370 samples = 600 Hz at 22 254 Hz
            Assert.InRange(crossings, 18, 22);
        }
        Assert.InRange(firstSounding, 0, 10);
        Assert.InRange(soundingFrames, 20, 120); // well under two seconds: a chime, not a stuck buzz
        Assert.Equal(soundingFrames, lastSounding - firstSounding + 1); // one chime, no gaps
    }

    [Fact]
    public void Sound_is_off_while_pb7_is_an_input_after_reset()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All.First(p => p.Id == "mac-plus"), new byte[128 * 1024]);
        Assert.True(machine.SoundMuted, string.Create(CultureInfo.InvariantCulture, $"ddrb {machine.Via.PortBDirection:X2}")); // the pin is pulled up
    }
}
