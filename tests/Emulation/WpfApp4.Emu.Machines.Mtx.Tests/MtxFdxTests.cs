using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Mtx;
using Xunit;

namespace WpfApp4.Emu.Machines.Mtx.Tests;

public sealed class MtxFdxTests
{
    [Fact]
    public void Out45ClearsFiveInchReadyUntilNextIndexAndRestoresItsPhase()
    {
        var fdx = new MtxFdxController();
        fdx.Insert(0, new TestDisk());
        fdx.Insert(1, new TestDisk(), new(EightInch: true));
        fdx.Out(4, 4);
        fdx.Advance(100_000, static _ => 0, static (_, _) => { });
        fdx.Out(5, 0);
        Assert.Equal(0xc0, fdx.In(4) & 0xc0);
        var state = fdx.Capture();
        fdx.Advance(699_999, static _ => 0, static (_, _) => { });
        Assert.Equal(0xc0, fdx.In(4) & 0xc0);
        fdx.Advance(1, static _ => 0, static (_, _) => { });
        Assert.Equal(0x80, fdx.In(4) & 0xc0);
        fdx.Restore(state);
        Assert.Equal(0xc0, fdx.In(4) & 0xc0);
        fdx.Out(4, 5);
        Assert.Equal(0x40, fdx.In(4) & 0xc0);
        fdx.Out(4, 4);
        fdx.Advance(799_999, static _ => 0, static (_, _) => { });
        Assert.Equal(0xc0, fdx.In(4) & 0xc0);
        fdx.Advance(1, static _ => 0, static (_, _) => { });
        Assert.Equal(0x80, fdx.In(4) & 0xc0);
    }

    [Fact]
    public void FdxReadsAllFourWdRegisters()
    {
        var bus = new MtxBus();
        bus.SetFdxAttached(true);
        bus.Out(0x41, 0x23);
        bus.Out(0x42, 0x07);
        bus.Out(0x43, 0x5a);
        Assert.Equal(0x23, bus.In(0x41));
        Assert.Equal(0x07, bus.In(0x42));
        Assert.Equal(0x5a, bus.In(0x43));
    }

    [Fact]
    public void CpuReadsSectorThroughDataRegisterWithoutDma()
    {
        byte[] program = [
            0x3e, 0x1c, 0xd3, 0x44, // Drive on, double density, DMA off.
            0x3e, 0x01, 0xd3, 0x42,
            0x3e, 0x80, 0xd3, 0x40,
            0x21, 0x00, 0xc0, 0x06, 0x00,
            0xdb, 0x44, 0xe6, 0x20, 0x28, 0xfa, // Wait for DRQ.
            0xdb, 0x43, 0x77, 0x23, 0x10, 0xf4, 0x76];
        var machine = MtxMachine.Create(osRom: program);
        machine.Bus.SetFdxAttached(true);
        var disk = new TestDisk();
        for (int i = 0; i < disk.Data.Length; i++) disk.Data[i] = (byte)i;
        machine.Bus.Fdx!.Insert(0, disk);
        machine.Machine.Run(2_000_000, CancellationToken.None);
        Assert.True(machine.Cpu.Halted);
        Assert.Equal(disk.Data, Enumerable.Range(0xc000, 256).Select(a => machine.Bus.Read((ushort)a)));
    }

    [Fact]
    public void CommunicationsBoardControlsSerialAndFdx()
    {
        var bus = new MtxBus();
        Assert.True(bus.CommunicationsAttached);
        bus.SetCommunicationsAttached(false);
        Assert.Equal(0xff, bus.In(0x0c));
        Assert.False(bus.ReceiveSerial(0x41));
        Assert.False(bus.ReceiveSerialB(0x42));
        Assert.Throws<InvalidOperationException>(() => bus.SetFdxAttached(true));
        var snapshot = bus.CaptureState();
        bus.SetCommunicationsAttached(true);
        bus.RestoreState(snapshot);
        Assert.False(bus.CommunicationsAttached);
        bus.SetCommunicationsAttached(true);
        bus.SetFdxAttached(true);
        Assert.Throws<InvalidOperationException>(() => bus.SetCommunicationsAttached(false));
    }

    [Fact]
    public void BootstrapRunsAndUnmapsUntilReset()
    {
        byte[] boot = new byte[MtxBus.RomSize];
        byte[] code = [0x3e, 0x42, 0x32, 0x10, 0xc0, 0xc3, 0x00, 0xc0];
        code.CopyTo(boot, 0);
        var machine = MtxMachine.Create(osRom: [0xf3]);
        machine.Bus.SetFdxAttached(true, boot);
        Assert.Equal(0x3e, machine.Bus.Read(0x2000));
        Assert.Equal(0x3e, machine.Bus.Read(0x4000));
        Assert.Equal(0x3e, machine.Bus.Read(0x6000));
        var mapped = machine.Bus.CaptureState();
        byte[] high = [0x3e, 0x80, 0xd3, 0x00, 0x76];
        for (int i = 0; i < high.Length; i++) machine.Bus.Write((ushort)(0xc000 + i), high[i]);
        machine.Machine.Run(10_000, CancellationToken.None);
        Assert.True(machine.Cpu.Halted);
        Assert.Equal(0x42, machine.Bus.Read(0xc010));
        machine.Bus.Write(0, 0x99);
        Assert.Equal(0x99, machine.Bus.Read(0));
        machine.Bus.Out(0, 0);
        Assert.Equal(0xf3, machine.Bus.Read(0));
        var unmapped = machine.Bus.CaptureState();
        machine.Bus.Reset();
        Assert.Equal(0x3e, machine.Bus.Read(0));
        machine.Bus.RestoreState(unmapped);
        Assert.Equal(0xf3, machine.Bus.Read(0));
        machine.Bus.RestoreState(mapped);
        Assert.Equal(0x3e, machine.Bus.Read(0));
    }

    [Fact]
    public void DeselectingDriveDoesNotStopItsMotorOrClearReady()
    {
        var bus = new MtxBus();
        bus.SetFdxAttached(true);
        bus.Fdx!.Insert(0, new TestDisk());
        bus.Out(0x44, 0x1c);
        bus.Out(0x44, 0x18);
        Assert.Equal(0, bus.In(0x40) & 0x80);
    }

    [Fact]
    public void FirstPageRegisterWriteReleasesFdxBootstrapEvenWhenZero()
    {
        var bus = new MtxBus(osRom: [0xf3]);
        byte[] boot = new byte[MtxBus.RomSize];
        boot[0] = 0x42;
        bus.SetFdxAttached(true, boot);
        Assert.Equal(0x42, bus.Read(0));
        bus.Out(0, 0);
        Assert.Equal(0xf3, bus.Read(0));
        bus.Reset();
        Assert.Equal(0x42, bus.Read(0));
    }

    [Fact]
    public void FdxStatusReportsDriveOptionsAndExcludesSdx()
    {
        var bus = new MtxBus();
        bus.SetFdxAttached(true);
        bus.Fdx!.Insert(3, new TestDisk(), new(EightInch: true, DoubleSided: false, DoubleTrack: false, StepRate: 3));
        bus.Out(0x44, 7);
        Assert.Equal(0x43, bus.In(0x44) & 0xcf);
        Assert.Throws<InvalidOperationException>(() => bus.SetSdxRom(new byte[8192]));
        bus.SetFdxAttached(false);
        Assert.Equal(0xff, bus.In(0x44));
        bus.SetSdxRom(new byte[8192]);
        Assert.Throws<InvalidOperationException>(() => bus.SetFdxAttached(true));
    }

    [Fact]
    public void FdxDriveWiringSurvivesMediaChangesAndStateRestore()
    {
        var bus = new MtxBus();
        bus.SetFdxAttached(true);
        var fdx = bus.Fdx!;
        fdx.ConfigureDrive(0, new(EightInch: true, DoubleSided: false, DoubleTrack: false, StepRate: 2));
        bus.Out(0x44, 4);
        Assert.Equal(0xc2, bus.In(0x44) & 0xcf);
        bus.InsertDisk(0, new TestDisk());
        Assert.Equal(0x42, bus.In(0x44) & 0xcf);
        var state = bus.CaptureState();
        bus.EjectDisk(0);
        Assert.Equal(0xc2, bus.In(0x44) & 0xcf);
        bus.InsertDisk(0, new TestDisk());
        Assert.Equal(0x42, bus.In(0x44) & 0xcf);
        fdx.ConfigureDrive(0, new());
        bus.RestoreState(state);
        Assert.Equal(0x42, bus.In(0x44) & 0xcf);
    }

    [Theory]
    [InlineData(false, false, 0xc0)]
    [InlineData(false, true, 0x80)]
    [InlineData(true, false, 0xc0)]
    [InlineData(true, true, 0x40)]
    public void FdxReportsSelectedDriveReadyLine(bool eightInch, bool selectedWithMedia, int expected)
    {
        var bus = new MtxBus();
        bus.SetFdxAttached(true);
        bus.Fdx!.ConfigureDrive(0, new(EightInch: eightInch));
        if (selectedWithMedia) bus.Fdx.Insert(0, new TestDisk());
        bus.Out(0x44, 4);
        Assert.Equal(expected, bus.In(0x44) & 0xc0);
        bus.Out(0x44, 0);
        Assert.Equal(0xc0, bus.In(0x44) & 0xc0);
    }

    [Fact]
    public void CpuWritesAndReadsSectorWithDma()
    {
        byte[] program = [
            0x3e, 0x3c, 0xd3, 0x44, 0x3e, 0x00, 0xd3, 0x46, 0x3e, 0xc0, 0xd3, 0x47,
            0x3e, 0x01, 0xd3, 0x42, 0x3e, 0x7c, 0xd3, 0x44, 0x3e, 0xa0, 0xd3, 0x40,
            0xdb, 0x40, 0xe6, 1, 0x20, 0xfa,
            0x3e, 0x00, 0xd3, 0x46, 0x3e, 0xc1, 0xd3, 0x47,
            0x3e, 0x3c, 0xd3, 0x44, 0x3e, 0x80, 0xd3, 0x40,
            0xdb, 0x40, 0xe6, 1, 0x20, 0xfa, 0x76];
        var machine = MtxMachine.Create(osRom: program);
        machine.Bus.SetFdxAttached(true);
        var disk = new TestDisk();
        machine.Bus.Fdx!.Insert(0, disk);
        for (int i = 0; i < 256; i++) machine.Bus.Write((ushort)(0xc000 + i), (byte)(i ^ 0xa5));
        machine.Machine.Run(2_000_000, CancellationToken.None);
        Assert.True(machine.Cpu.Halted);
        Assert.Equal(Enumerable.Range(0, 256).Select(i => (byte)(i ^ 0xa5)), disk.Data);
        Assert.Equal(disk.Data, Enumerable.Range(0xc100, 256).Select(a => machine.Bus.Read((ushort)a)));
        Assert.Equal(0xc200, machine.Bus.Fdx.Capture().DmaAddress);
    }

    [Fact]
    public void RestoresDmaPositionDuringTransfer()
    {
        var bus = new MtxBus();
        bus.SetFdxAttached(true);
        var disk = new TestDisk();
        for (int i = 0; i < disk.Data.Length; i++) disk.Data[i] = (byte)i;
        bus.Fdx!.Insert(2, disk);
        bus.Out(0x44, 0x3e);
        Assert.Equal(0x0c, bus.In(0x44) & 0x4f);
        bus.Out(0x46, 0); bus.Out(0x47, 0xc0);
        bus.Out(0x42, 1); bus.Out(0x40, 0x80);
        for (int i = 0; i < 100_000 && bus.Fdx.Capture().DmaAddress < 0xc010; i++) bus.Advance(32);
        var state = bus.CaptureState();
        Assert.InRange(state.Fdx!.DmaAddress, (ushort)0xc010, (ushort)0xc0fe);
        bus.Advance(100_000);
        bus.RestoreState(state);
        bus.Advance(100_000);
        Assert.Equal(disk.Data, Enumerable.Range(0xc000, 256).Select(a => bus.Read((ushort)a)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestoresProgrammedIoDuringSectorTransfer(bool write)
    {
        var bus = new MtxBus();
        bus.SetFdxAttached(true);
        var disk = new TestDisk();
        for (int i = 0; i < disk.Data.Length; i++) disk.Data[i] = (byte)(i ^ 0xa5);
        bus.Fdx!.Insert(0, disk);
        bus.Out(0x44, 0x1c);
        bus.Out(0x42, 1);
        bus.Out(0x40, write ? (byte)0xa0 : (byte)0x80);

        byte Transfer(int index)
        {
            for (int i = 0; i < 10_000 && (bus.In(0x44) & 0x20) == 0; i++) bus.Advance(32);
            Assert.NotEqual(0, bus.In(0x44) & 0x20);
            if (!write) return bus.In(0x43);
            bus.Out(0x43, (byte)(index ^ 0x5a));
            return 0;
        }

        for (int i = 0; i < 17; i++) Transfer(i);
        var state = bus.CaptureState();
        byte[] first = new byte[239];
        for (int i = 17; i < 256; i++) first[i - 17] = Transfer(i);
        bus.Advance(1000);
        bus.RestoreState(state);
        byte[] second = new byte[239];
        for (int i = 17; i < 256; i++) second[i - 17] = Transfer(i);
        bus.Advance(1000);
        Assert.Equal(first, second);
        if (write) Assert.Equal(Enumerable.Range(0, 256).Select(i => (byte)(i ^ 0x5a)), disk.Data);
        else Assert.Equal(disk.Data.Skip(17), second);
    }

    private sealed class TestDisk : IDiskImage
    {
        public byte[] Data { get; } = new byte[256];
        public int Tracks => 40;
        public int Sides => 2;
        public int SectorsPerTrack => 1;
        public int SectorSize => 256;
        public bool IsWritable => true;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => Data;
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => data.CopyTo(Data);
    }
}
