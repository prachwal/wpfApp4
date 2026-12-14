using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class AtBusSaveStateTests
{
    private const string Profile = "pc5170-ega";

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

        var optional = new AtBus(profile: Profile, bios: PcAtMachine.CreateTestBios(), adLib: true);
        optional.SaveStateSupported.Should().BeFalse();
        var capture = () => optional.CaptureState();
        capture.Should().Throw<NotSupportedException>();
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

    private static BuiltMachine Build(byte[]? bios = null) => PcAtMachine.Create(
        new MachineProfile(Profile, "80286", PcAtMachine.ClockHz, [], [], []), bios ?? PcAtMachine.CreateTestBios());
}
