using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcSpeakerBusTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModeZeroPwm_ReachesHostAudio_AndSnapshotRestoresIt(bool at)
    {
        var bios = PcAtMachine.CreateTestBios();
        var pc = at ? null : (PcBus)PcMachine.Create(
            new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []), bios).Machine.Bus;
        var atBus = at ? new AtBus(bios: bios, egaAdapter: false, cmosStorageDirectory: AtTestSupport.TempCmosDirectory()) : null;

        void Write(ushort port, byte value)
        {
            if (atBus is not null) atBus.Out(port, value);
            else pc!.Out(port, value);
        }
        void Advance(long cycles)
        {
            if (atBus is not null) atBus.Advance(cycles);
            else pc!.Advance(cycles);
        }
        void Pulse(byte count)
        {
            Write(0x43, 0xB0);
            Write(0x42, count);
            Write(0x42, 0);
            Advance(240);
        }
        short[] Read()
        {
            var samples = new short[100];
            var count = atBus is not null ? atBus.ReadSamples(samples) : pc!.ReadSamples(samples);
            Assert.Equal(samples.Length, count);
            return samples;
        }

        if (!at) Write(0x63, 0x99);
        Write(0x61, 3);
        for (var i = 0; i < 60; i++) Pulse((byte)(i % 2 == 0 ? 8 : 32));
        var initial = Read();
        Assert.Contains(initial, sample => sample > 0);
        Assert.Contains(initial, sample => sample < 0);
        if (atBus is not null) atBus.ReadSamples(new short[64]);
        else pc!.ReadSamples(new short[64]);
        var pcState = pc?.CaptureState();
        var atState = atBus?.CaptureState();
        for (var i = 0; i < 60; i++) Pulse((byte)(i % 2 == 0 ? 16 : 40));
        var expected = Read();
        if (atBus is not null) atBus.RestoreState(atState!);
        else pc!.RestoreState(pcState!);
        for (var i = 0; i < 60; i++) Pulse((byte)(i % 2 == 0 ? 16 : 40));
        Assert.Equal(expected, Read());
    }
}
