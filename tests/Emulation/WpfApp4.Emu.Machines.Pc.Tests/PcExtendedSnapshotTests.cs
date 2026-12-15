using System.IO;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcExtendedSnapshotTests
{
    [Fact]
    public void ScaledXtRestoresVgaFpuAudioAndAtFloppyAndChecksFirmware()
    {
        var profile = new MachineProfile("custom-xt", "8086", 8_000_000, [], [], []);
        var hardware = new PcHardware(EgaAdapter: true, VgaAdapter: true, AtCompatibleFdc: true,
            Coprocessor: true, AdLib: true, Covox: true);
        byte[] bios = new byte[0x2000];
        var original = PcMachine.Create(profile, bios, hardware);
        var bus = (PcBus)original.Machine.Bus;
        bus.Advance(3);
        bus.Write(0x500, 0xA5);
        var state = PcSaveState.Deserialize(PcSaveState.Capture(profile.Name, 3, original).Serialize());
        var copy = PcMachine.Create(profile, bios, hardware);
        state.RestoreTo(copy);
        ((PcBus)copy.Machine.Bus).Advance(7);
        bus.Advance(7);
        Assert.Equal(PcSaveState.Capture(profile.Name, 10, original).Serialize(),
            PcSaveState.Capture(profile.Name, 10, copy).Serialize());

        bios[0] = 1;
        var wrong = PcMachine.Create(profile, bios, hardware);
        var wrongBus = (PcBus)wrong.Machine.Bus;
        wrongBus.Write(0x500, 0x33);
        Assert.Throws<InvalidDataException>(() => state.RestoreTo(wrong));
        Assert.Equal(0x33, wrongBus.Read(0x500));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AtSnapshotsSupportCustomVideoRamAndClock(bool mda, bool hercules)
    {
        var bus = new AtBus(ramBytes: 4 * 1024 * 1024, profile: "custom-at", cpuClockHz: 10_000_000,
            bios: new byte[0x40000], egaAdapter: false, mdaAdapter: mda, herculesAdapter: hercules,
            systemControlPortA: true);
        bus.Write(0x500, 0xA5);
        var saved = bus.CaptureState();
        bus.Write(0x500, 0x11);
        bus.RestoreState(saved);
        Assert.Equal(0xA5, bus.Read(0x500));
        Assert.Null(saved.Ega);
        Assert.Null(saved.Vga);

        var wrong = new AtBus(ramBytes: 4 * 1024 * 1024, profile: "custom-at", cpuClockHz: 10_000_000,
            bios: new byte[0x40000], egaAdapter: false, systemControlPortA: false);
        wrong.Write(0x500, 0x33);
        Assert.Throws<InvalidDataException>(() => wrong.RestoreState(saved));
        Assert.Equal(0x33, wrong.Read(0x500));
    }

    [Fact]
    public void Custom386DriveConfigurationRetainsCpuModelAndRestores()
    {
        var profile = new MachineProfile("custom-386", "80386", 16_000_000, [], [], []);
        var hardware = new Pc386Hardware(RamBytes: 4 * 1024 * 1024, DriveB: false, DriveAType: 4);
        var machine = Pc386Machine.Create(profile, hardware: hardware);
        var bus = (AtBus)machine.Machine.Bus;
        bus.Write(0x500, 0xA5);
        var saved = PcSaveState.Capture(profile.Name, 0, machine);
        Assert.Equal(PcSaveState.Pc386Version, saved.Version);
        Assert.Equal(Cpu80386Model.I80386DX, saved.AtBus!.CpuModel);
        var copy = Pc386Machine.Create(profile, hardware: hardware);
        PcSaveState.Deserialize(saved.Serialize()).RestoreTo(copy);
        Assert.Equal(0xA5, ((AtBus)copy.Machine.Bus).Read(0x500));
    }

    [Fact]
    public void CassetteRecordingRestoresWithoutWritingHostFile()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            File.WriteAllBytes(path, WavInfo.EmptyHeader(CassetteDeck.RecordSampleRate));
            var deck = new CassetteDeck(() => true, _ => { }, () => true, PcMachine.ClockHz);
            deck.Insert(path, writable: true);
            var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
            var machine = PcMachine.Create(profile, new byte[0x2000]);
            var bus = (PcBus)machine.Machine.Bus;
            bus.Cassette = deck;
            deck.Record();
            deck.Advance(PcMachine.ClockHz / 10);
            var saved = PcSaveState.Capture(profile.Name, 0, machine);
            deck.Advance(PcMachine.ClockHz / 10);
            PcSaveState.Deserialize(saved.Serialize()).RestoreTo(machine);
            Assert.Equal(saved.Bus!.Cassette!.Position, deck.Position.TotalSeconds, 5);
            Assert.Equal(44, new FileInfo(path).Length);
            deck.Stop();
            Assert.True(new FileInfo(path).Length > 44);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ChangedCassetteImageRejectsRestoreBeforeRamChanges()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            File.WriteAllBytes(path, WavInfo.EmptyHeader(CassetteDeck.RecordSampleRate));
            var deck = new CassetteDeck(() => true, _ => { }, () => false, PcMachine.ClockHz);
            deck.Insert(path, writable: false);
            var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
            var machine = PcMachine.Create(profile, new byte[0x2000]);
            var bus = (PcBus)machine.Machine.Bus;
            bus.Cassette = deck;
            var saved = PcSaveState.Capture(profile.Name, 0, machine);
            bus.Write(0x500, 0x33);
            File.AppendAllText(path, "changed");
            Assert.Throws<InvalidDataException>(() => saved.RestoreTo(machine));
            Assert.Equal(0x33, bus.Read(0x500));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
