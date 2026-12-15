using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class Pc386SaveStateTests
{
    [Fact]
    public void RestoreState_WithSparseRam_RestoresPagesAndRejectsInvalidPages()
    {
        var profile = new MachineProfile("pc386-vga", "80386", Pc386Machine.ClockHz, [], [], []);
        byte[] rom = new byte[512];
        rom[0] = 0x55; rom[1] = 0xAA;
        var hardware = new Pc386Hardware(RamBytes: 64 * 1024 * 1024, VgaAdapter: true, CdRom: true);
        var original = Pc386Machine.Create(profile, Pc386Machine.CreateTestBios(), hardware, rom);
        var bus = (AtBus)original.Machine.Bus;
        bus.Out(0x92, 2);
        bus.Write(0x01000000, 0x11);
        bus.Write(0x02001000, 0x22);
        bus.Write(0x03FFF000, 0x33);
        var state = PcSaveState.Deserialize(PcSaveState.Capture(profile.Name, 0, original).Serialize());
        var pages = state.AtBus!.ExtendedRamPages!;
        pages.Length.Should().Be(3);

        var copy = Pc386Machine.Create(profile, Pc386Machine.CreateTestBios(), hardware, rom);
        var restored = (AtBus)copy.Machine.Bus;
        restored.Out(0x92, 2);
        restored.Write(0x03000000, 0xFF);
        state.RestoreTo(copy);
        restored.Read(0x01000000).Should().Be(0x11);
        restored.Read(0x02001000).Should().Be(0x22);
        restored.Read(0x03FFF000).Should().Be(0x33);
        restored.Read(0x03000000).Should().Be(0);

        foreach (AtBusRamPage[] invalidPages in new AtBusRamPage[][]
        {
            [pages[0], pages[0]],
            [new(-1, pages[0].Data)],
            [new(int.MaxValue, pages[0].Data)],
            [new(0, new byte[4095])],
        })
        {
            var invalid = state.AtBus with { ExtendedRamPages = invalidPages };
            var restore = () => restored.RestoreState(invalid);
            restore.Should().Throw<InvalidDataException>();
        }
        var missing = () => restored.RestoreState(state.AtBus with { ExtendedRamPages = null });
        missing.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void RestoreState_WithOptional387_RequiresMatchingCoprocessor()
    {
        var profile = new MachineProfile("pc386-vga", "80386", Pc386Machine.ClockHz, [], [], []);
        byte[] rom = new byte[512];
        rom[0] = 0x55; rom[1] = 0xAA;
        var hardware = new Pc386Hardware(VgaAdapter: true, CdRom: true);
        var without = Pc386Machine.Create(profile, Pc386Machine.CreateTestBios(), hardware, rom);
        var withFpu = Pc386Machine.Create(profile, Pc386Machine.CreateTestBios(), hardware with { Coprocessor = true }, rom);
        var withoutBus = (AtBus)without.Machine.Bus;
        var withBus = (AtBus)withFpu.Machine.Bus;
        withoutBus.SaveStateSupported.Should().BeTrue();
        withBus.SaveStateSupported.Should().BeTrue();
        var withoutState = withoutBus.CaptureState();
        var withState = withBus.CaptureState();
        withState.Fpu387.Should().NotBeNull();
        var missing = () => withoutBus.RestoreState(withState);
        var extra = () => withBus.RestoreState(withoutState);
        missing.Should().Throw<InvalidDataException>();
        extra.Should().Throw<InvalidDataException>();
    }

    [Theory]
    [InlineData("pc386-vga", "80386", 20_000_000L, false)]
    [InlineData("pc486sx-vga", "80486sx", 25_000_000L, false)]
    [InlineData("pc486dx-vga", "80486dx", 33_000_000L, true)]
    [InlineData("pc486dx2-vga", "80486dx2", 66_000_000L, true)]
    public void RestoreState_ShouldResumeFixedVgaProfile(string id, string model, long clock, bool hasFpu)
    {
        var profile = new MachineProfile(id, model, clock, [], [], []);
        byte[] bios = Pc386Machine.CreateTestBios();
        new byte[] { 0xD9, 0xE8, 0xD9, 0xE8, 0xF4 }.CopyTo(bios, 0);
        new byte[] { 0xEA, 0x00, 0x00, 0x00, 0xF0 }.CopyTo(bios, 0xFFF0);
        byte[] rom = new byte[512];
        rom[0] = 0x55; rom[1] = 0xAA;
        var hardware = new Pc386Hardware(VgaAdapter: true, CdRom: true);
        var original = Pc386Machine.Create(profile, bios, hardware, rom);
        var bus = (AtBus)original.Machine.Bus;
        bus.SaveStateSupported.Should().BeTrue();
        bus.Out(0x92, 2);
        bus.Write(0x100000, 0xA5);
        bus.Out(0x3C8, 17); bus.Out(0x3C9, 0x11); bus.Out(0x3C9, 0x22);
        var cpu = (Cpu80386)original.Machine.Cpu;
        cpu.Step();
        if (hasFpu) cpu.Step();
        byte[] saved = PcSaveState.Capture(id, 0, original).Serialize();
        var state = PcSaveState.Deserialize(saved);
        state.Version.Should().Be(PcSaveState.Pc386Version);
        state.AtBus!.Cd.Should().NotBeNull();
        (state.AtBus.Fpu387 is not null).Should().Be(hasFpu);
        if (hasFpu) state.AtBus.Fpu387!.Core.State.Stack[7].Should().Be(1.0);

        var copy = Pc386Machine.Create(profile, bios, hardware, rom);
        state.RestoreTo(copy);
        var restored = (AtBus)copy.Machine.Bus;
        restored.Read(0x100000).Should().Be(0xA5);
        restored.Out(0x3C9, 0x33); restored.Out(0x3C7, 17);
        restored.In(0x3C9).Should().Be(0x11);
        restored.In(0x3C9).Should().Be(0x22);
        restored.In(0x3C9).Should().Be(0x33);
        cpu.Step(); ((Cpu80386)copy.Machine.Cpu).Step();
        ((Cpu80386)copy.Machine.Cpu).Capture().State.Should().Equal(cpu.Capture().State);

        rom[10] ^= 1;
        var different = Pc386Machine.Create(profile, bios, hardware, rom);
        var mismatch = () => state.RestoreTo(different);
        mismatch.Should().Throw<InvalidDataException>();
        var otherClock = profile with { CpuClockHz = clock + 1 };
        var other = Pc386Machine.Create(otherClock, bios, hardware, rom);
        ((AtBus)other.Machine.Bus).SaveStateSupported.Should().BeTrue();
        Action wrongClock = () => state.RestoreTo(other);
        wrongClock.Should().Throw<InvalidDataException>();
    }
}
