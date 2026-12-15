using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Emu.Cpu.I80286;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class AtBusSaveStateTests
{
    private const string Profile = "pc5170-ega";

    [Fact]
    public void RestoreState_WithPs2Mouse_PreservesPendingMotionAndInterrupt()
    {
        var profile = new MachineProfile(Profile, "80286", PcAtMachine.ClockHz, [], [], []);
        var hardware = new PcAtHardware(Ps2Mouse: true);
        var original = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(), hardware);
        var bus = (AtBus)original.Machine.Bus;
        var keyboard = bus.KeyboardController;
        keyboard.Out(0x64, 0x60); keyboard.Out(0x60, 0x03);
        keyboard.Out(0x64, 0xD4); keyboard.Out(0x60, 0xF4);
        keyboard.Advance(100_000);
        while ((keyboard.In(0x64) & 1) != 0) { _ = keyboard.In(0x60); keyboard.Advance(100_000); }
        keyboard.TryMoveMouse(-5, 7, 1).Should().BeTrue();
        var saved = PcSaveState.Deserialize(PcSaveState.Capture(Profile, 0, original).Serialize());
        var copy = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(), hardware);
        saved.RestoreTo(copy);
        var restored = (AtBus)copy.Machine.Bus;
        bus.Advance(100_000); restored.Advance(100_000);
        bus.InterruptController.CaptureState().Slave.Request.Should().Be(restored.InterruptController.CaptureState().Slave.Request);
        keyboard.In(0x64).Should().Be(restored.KeyboardController.In(0x64));
        keyboard.In(0x60).Should().Be(restored.KeyboardController.In(0x60));
        var noMouse = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios());
        var mismatch = () => saved.RestoreTo(noMouse);
        mismatch.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void RestoreState_ShouldReproduceDevicesAndPendingKeyboardInput()
    {
        BuiltMachine original = Build();
        var bus = (AtBus)original.Machine.Bus;
        bus.Write(0x0500, 0xA5);
        bus.Out(0x3C4, 2); bus.Out(0x3C5, 0x0F);
        bus.Write(0xA0000, 0x5A);
        bus.Out(0x43, 0x36); bus.Out(0x40, 0); bus.Out(0x40, 0x10);
        bus.Out(0x81, 0x12);
        bus.Out(0x70, 0x0B); bus.Out(0x71, 0x42);
        bus.Out(0x1F3, 0x22); bus.Out(0x1F7, 0xEF);
        bus.Out(0x80, 0x5A);
        bus.Advance(12_345);
        bus.KeyboardInput.TryEnqueueInput((byte)'A').Should().BeTrue();
        byte[] saved = PcSaveState.Capture(Profile, 0, original).Serialize();

        BuiltMachine copy = Build();
        PcSaveState.Deserialize(saved).RestoreTo(copy);
        PcSaveState.Capture(Profile, 0, copy).Serialize().Should().Equal(saved);

        bus.Advance(100_000);
        ((AtBus)copy.Machine.Bus).Advance(100_000);
        PcSaveState.Capture(Profile, 0, copy).Serialize()
            .Should().Equal(PcSaveState.Capture(Profile, 0, original).Serialize());
    }

    [Fact]
    public void RestoreState_ShouldRejectDifferentBiosAndOptionalHardware()
    {
        BuiltMachine original = Build();
        PcSaveState state = PcSaveState.Capture(Profile, 0, original);
        byte[] otherBios = PcAtMachine.CreateTestBios();
        otherBios[0x1234] ^= 1;

        var differentBios = () => state.RestoreTo(Build(otherBios));
        differentBios.Should().Throw<InvalidDataException>();

        var optional = new AtBus(profile: Profile, bios: PcAtMachine.CreateTestBios(), com1: true);
        optional.Com1!.FarReceived += _ => { };
        optional.SaveStateSupported.Should().BeTrue();
        var saved = optional.CaptureState();
        optional.RestoreState(saved);
    }

    [Fact]
    public void RestoreState_ShouldRequireTheSameEgaOptionRom()
    {
        var profile = new MachineProfile(Profile, "80286", PcAtMachine.ClockHz, [], [], []);
        var rom = new byte[512];
        rom[0] = 0x55;
        rom[1] = 0xAA;
        var original = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(), egaBios: rom);
        var state = PcSaveState.Capture(Profile, 0, original);

        var copy = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(), egaBios: rom);
        state.RestoreTo(copy);
        PcSaveState.Capture(Profile, 0, copy).Serialize().Should().Equal(state.Serialize());

        rom[10] ^= 1;
        var different = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(), egaBios: rom);
        var restore = () => state.RestoreTo(different);
        restore.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void RestoreState_WithVga_ShouldRestoreMode13hAndRequireTheSameRom()
    {
        const string profileKey = "pc5170-vga";
        var profile = new MachineProfile(profileKey, "80286", PcAtMachine.ClockHz, [], [], []);
        var hardware = new PcAtHardware(VgaAdapter: true);
        var rom = new byte[512];
        rom[0] = 0x55;
        rom[1] = 0xAA;
        var original = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(), hardware, rom);
        var bus = (AtBus)original.Machine.Bus;
        bus.Out(0x3C4, 2); bus.Out(0x3C5, 0x0F);
        bus.Out(0x3C4, 4); bus.Out(0x3C5, 0x0E);
        bus.Out(0x3CE, 5); bus.Out(0x3CF, 0x40);
        bus.Out(0x3CE, 6); bus.Out(0x3CF, 0x05);
        bus.Out(0x3C0, 0x30); bus.Out(0x3C0, 0x41);
        bus.Out(0x3D4, 1); bus.Out(0x3D5, 0x4F);
        bus.Out(0x3D4, 7); bus.Out(0x3D5, 0x02);
        bus.Out(0x3D4, 0x12); bus.Out(0x3D5, 0x8F);
        bus.Out(0x3D4, 9); bus.Out(0x3D5, 0x80);
        bus.Out(0x3D4, 0x13); bus.Out(0x3D5, 0x28);
        bus.Write(EgaAdapter.ApertureStart, 0x5A);
        bus.Out(0x3C8, 17);
        bus.Out(0x3C9, 0x11); bus.Out(0x3C9, 0x22);

        byte[] saved = PcSaveState.Capture(profileKey, 0, original).Serialize();
        var copy = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(), hardware, rom);
        PcSaveState.Deserialize(saved).RestoreTo(copy);
        PcSaveState.Capture(profileKey, 0, copy).Serialize().Should().Equal(saved);
        var restored = (AtBus)copy.Machine.Bus;
        var vga = (VgaAdapter)restored.Ega!;
        vga.GraphicsWidth.Should().Be(320);
        vga.GraphicsHeight.Should().Be(200);
        var pixels = new byte[320 * 200];
        vga.CopyGraphicsFrameTo(pixels);
        pixels[0].Should().Be(0x5A);
        restored.Out(0x3C9, 0x33);
        restored.Out(0x3C7, 17);
        restored.In(0x3C9).Should().Be(0x11);
        restored.In(0x3C9).Should().Be(0x22);
        restored.In(0x3C9).Should().Be(0x33);

        rom[10] ^= 1;
        var different = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(), hardware, rom);
        var restore = () => PcSaveState.Deserialize(saved).RestoreTo(different);
        restore.Should().Throw<InvalidDataException>();
        var missingRom = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(), hardware);
        ((AtBus)missingRom.Machine.Bus).SaveStateSupported.Should().BeTrue();
        Action restoreWithoutRom = () => PcSaveState.Deserialize(saved).RestoreTo(missingRom);
        restoreWithoutRom.Should().Throw<InvalidDataException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestoreState_With80287_ShouldPreserveBusyStackAndEnvironment(bool vga)
    {
        string profileKey = vga ? "pc5170-vga" : Profile;
        var profile = new MachineProfile(profileKey, "80286", PcAtMachine.ClockHz, [], [], []);
        var hardware = new PcAtHardware(VgaAdapter: vga, Coprocessor: true);
        var bios = PcAtMachine.CreateTestBios();
        new byte[] { 0xDB, 0xE4, 0xD9, 0xE8, 0xD9, 0xE8, 0xF4 }.CopyTo(bios, 0);
        new byte[] { 0xEA, 0x00, 0x00, 0x00, 0xF0 }.CopyTo(bios, 0xFFF0);
        byte[]? rom = vga ? new byte[512] : null;
        if (rom is not null) { rom[0] = 0x55; rom[1] = 0xAA; }
        ReadOnlyMemory<byte>? videoRom = null;
        if (rom is not null) videoRom = rom.AsMemory();
        var original = PcAtMachine.Create(profile, bios, hardware, videoRom);
        var cpu = (Cpu80286)original.Machine.Cpu;
        cpu.Step(); // far jump
        cpu.Step(); // FSETPM
        cpu.Step(); // FLD1
        byte[] saved = PcSaveState.Capture(profileKey, 0, original).Serialize();
        var state = PcSaveState.Deserialize(saved);
        state.AtBus!.Fpu.Should().NotBeNull();
        state.AtBus.Fpu!.ProtectedEnvironment.Should().BeTrue();
        state.AtBus.Fpu.Core.BusyCycles.Should().BeGreaterThan(0);
        state.AtBus.Fpu.Core.State.Stack[7].Should().Be(1.0);
        state.AtBus.Fpu.Core.State.SlotOccupied[7].Should().BeTrue();

        var copy = PcAtMachine.Create(profile, bios, hardware, videoRom);
        state.RestoreTo(copy);
        PcSaveState.Capture(profileKey, 0, copy).Serialize().Should().Equal(saved);
        cpu.Step();
        ((Cpu80286)copy.Machine.Cpu).Step();
        PcSaveState.Capture(profileKey, 0, copy).Serialize()
            .Should().Equal(PcSaveState.Capture(profileKey, 0, original).Serialize());

        var noFpu = PcAtMachine.Create(profile, bios, hardware with { Coprocessor = false }, videoRom);
        var missingFpu = () => state.RestoreTo(noFpu);
        missingFpu.Should().Throw<InvalidDataException>();
        var noFpuState = PcSaveState.Capture(profileKey, 0, noFpu);
        var extraFpu = () => noFpuState.RestoreTo(copy);
        extraFpu.Should().Throw<InvalidDataException>();
        var invalid = state with { AtBus = state.AtBus with { Fpu = state.AtBus.Fpu with { Core = state.AtBus.Fpu.Core with { BusyCycles = -1 } } } };
        var invalidFpu = () => invalid.RestoreTo(copy);
        invalidFpu.Should().Throw<InvalidDataException>();
    }

    private static BuiltMachine Build(byte[]? bios = null) => PcAtMachine.Create(
        new MachineProfile(Profile, "80286", PcAtMachine.ClockHz, [], [], []), bios ?? PcAtMachine.CreateTestBios());
}
