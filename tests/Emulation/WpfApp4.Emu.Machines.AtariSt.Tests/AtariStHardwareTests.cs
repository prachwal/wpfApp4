using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Machines.AtariSt;

namespace WpfApp4.Emu.Machines.AtariSt.Tests;

public sealed class AtariStHardwareTests
{
    [Fact]
    public void BusEnforcesSupervisorAccessAndMapsRomVectors()
    {
        var (bus, _, _, _, _, _) = Create();
        Assert.Equal(0x20, bus.ReadByte(0, M68kFunctionCode.SupervisorData));
        Assert.Equal(0, bus.ReadByte(1, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x20, bus.ReadByte(0x00FC0000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(0x00FF8240, M68kFunctionCode.UserData));
        Assert.True(bus.ConsumeBusError());
        bus.WriteByte(0xFF8240, 0x77, M68kFunctionCode.UserData);
        Assert.True(bus.ConsumeBusError());
        Assert.Equal(0x00, bus.ReadByte(0x00FF8240, M68kFunctionCode.SupervisorData));
        Assert.False(bus.ConsumeBusError());
        bus.WriteByte(0, 0x12, M68kFunctionCode.SupervisorData);
        Assert.False(bus.VectorShadow);
        Assert.Equal(0x12, bus.ReadByte(0, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void AbsentBlitterRaisesBusErrorInSupervisorMode()
    {
        // The 520/1040 ST has no blitter; TOS probes $FF8A00 and relies on the bus error.
        var (bus, _, _, _, _, _) = Create();
        bus.ReadByte(0x00FF8A3C, M68kFunctionCode.SupervisorData);
        Assert.True(bus.ConsumeBusError());
        bus.WriteByte(0x00FF8A00, 0, M68kFunctionCode.SupervisorData);
        Assert.True(bus.ConsumeBusError());
    }

    [Fact]
    public void FullIkbdQueueDropsWholeMousePackets()
    {
        AtariStIkbd ikbd = new(new Mfp68901(8_021_247));
        for (int i = 0; i < 100; i++) ikbd.MouseMove(1, 1);
        byte[] queued = ikbd.CaptureState().Receive;
        Assert.Equal(0, queued.Length % 3); // a cut packet would desynchronise the guest's mouse parser
        Assert.NotEmpty(queued);
    }

    [Fact]
    public void YmAndAciaRegistersDecodeEvenBusLanesSeparately()
    {
        var (bus, _, _, _, _, _) = Create();
        bus.WriteByte(0xFF8800, 3, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xFF8801, 5, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xFF8802, 0x02, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x02, bus.ReadByte(0xFF8800, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(0xFF8801, M68kFunctionCode.SupervisorData));
        bus.WriteByte(0xFFFC02, 0x80, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xFFFC03, 0x01, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x02, bus.ReadByte(0xFFFC04, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(0xFFFC05, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void CpuWordWriteToIoFromUserModeTakesBusErrorVector()
    {
        var (bus, _, _, _, _, _) = Create();
        bus.Ram[8] = 0; bus.Ram[9] = 0; bus.Ram[10] = 3; bus.Ram[11] = 0;
        bus.Ram[0x200] = 0x31; bus.Ram[0x201] = 0xC0; // MOVE.W D0,($FF8604).L
        bus.Ram[0x202] = 0x00; bus.Ram[0x203] = 0xFF; bus.Ram[0x204] = 0x86; bus.Ram[0x205] = 0x04;
        Cpu68000 cpu = new(bus);
        Cpu68000 debug = cpu;
        debug.SetRegister("PC", 0x200);
        debug.SetRegister("SR", 0x0000);
        cpu.Step();
        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x2000, debug.GetRegister("SR") & 0x2000);
    }

    [Fact]
    public void ShifterDecodesLowMediumHighPlanarPixelsAndTiming()
    {
        var shifter = new AtariStShifter();
        var ram = new byte[512 * 1024];
        Span<uint> frame = stackalloc uint[AtariStShifter.Width * AtariStShifter.Height];
        shifter.Write(0x42, 0x07); // palette 1: red
        shifter.Write(0x43, 0x00);
        ram[0] = 0x80; ram[1] = 0; // plane 0, pixel 0
        shifter.Render(ram, frame);
        Assert.Equal(0xFFFF0000u, frame[0]);
        Assert.Equal(0xFF000000u, frame[2]);
        shifter.Write(0x60, 1);
        shifter.Write(0x42, 0x00); shifter.Write(0x43, 0x70); // green
        shifter.Render(ram, frame);
        Assert.Equal(0xFF00FF00u, frame[0]);
        shifter.Write(0x60, 2);
        ram[0] = 0x80;
        shifter.Render(ram, frame);
        Assert.Equal(0xFFFFFFFFu, frame[0]);
        shifter.Advance(512L * 313, AtariStProfile.All[0], ram);
        Assert.Equal(4, shifter.InterruptLevel);
        shifter.AcknowledgeInterrupt(4);
        Assert.Equal(0, shifter.LineRemainder);
        shifter.Advance(100, AtariStProfile.All[0], ram);
        Assert.Equal(100, shifter.LineRemainder);
    }

    [Fact]
    public void MfpTimerCUsesMfpClockAndVectorPriorityMasking()
    {
        var mfp = new Mfp68901();
        mfp.Write(0x0B, 0x40);
        mfp.Write(4, 0x20); // enable source 5, timer C
        mfp.Write(10, 0x20); // unmask source 5
        mfp.Write(0x11, 0xC0); // timer C data: 64 prescale × 192 = 200 Hz
        mfp.Write(0x0E, 0x50); // timer C prescale 64
        mfp.Advance(8_021_247 / 200 + 1);
        Assert.True(mfp.InterruptPending);
        Assert.Equal(0x45, mfp.Acknowledge());
    }

    [Theory]
    [InlineData(0x40, 0x47, 0x46)]
    [InlineData(0x48, 0x47, 0x46)]
    public void MfpAcknowledgesHighestPriorityAndHonorsEoiMode(byte vectorRegister, byte first, byte second)
    {
        var mfp = new Mfp68901();
        mfp.Write(0x0B, vectorRegister);
        mfp.Write(1, 0x00); // falling edge on GPIP4/5
        mfp.Write(4, 0xC0); // enable interrupt sources 6 and 7
        mfp.Write(10, 0xC0); // unmask both
        mfp.GpipInput = 0xCF;
        Assert.Equal(first, mfp.Acknowledge());
        if (vectorRegister == 0x40)
        {
            Assert.Equal(0xFF, mfp.Acknowledge());
            mfp.Write(8, 0x00); // software EOI clears in-service source 7
        }
        Assert.Equal(second, mfp.Acknowledge());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(4, 6)]
    [InlineData(5, 7)]
    [InlineData(6, 14)]
    [InlineData(7, 15)]
    public void MfpGpipPinsMapToHardwareInterruptSources(int gpipPin, int expectedSource)
    {
        var mfp = new Mfp68901();
        mfp.Write(0x0B, 0x40);
        mfp.Write(1, 0x00); // falling edge on all GPIP pins
        mfp.Write(3, 0xFF); // enable sources 8..15
        mfp.Write(4, 0xFF); // enable sources 0..7
        mfp.Write(9, 0xFF); // unmask sources 8..15
        mfp.Write(10, 0xFF); // unmask sources 0..7
        mfp.GpipInput = (byte)(0xFF & ~(1 << gpipPin));
        Assert.Equal((byte)(0x40 | expectedSource), mfp.Acknowledge());
    }

    [Fact]
    public void YmWriteWordBigEndianUsesHighByteAcrossMirrorRange()
    {
        var (bus, _, _, _, _, _) = Create();
        bus.WriteWordBigEndian(0x00FF_8800, 0x0355, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(0x00FF_8802, 0x0A11, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x0A, bus.ReadByte(0x00FF_8800, M68kFunctionCode.SupervisorData));

        bus.WriteWordBigEndian(0x00FF_8804, 0x0299, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(0x00FF_8806, 0x3477, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x34, bus.ReadByte(0x00FF_8800, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void IkbdMouseButtonsFollowAtariStBitsAndRingBufferDoesNotAllocate()
    {
        var mfp = new Mfp68901();
        var ikbd = new AtariStIkbd(mfp);

        ikbd.MouseButtons(left: true, right: false);
        Assert.Equal(0xFA, ikbd.Read(1));
        Assert.Equal(0x00, ikbd.Read(1));
        Assert.Equal(0x00, ikbd.Read(1));

        ikbd.MouseButtons(left: false, right: true);
        Assert.Equal(0xF9, ikbd.Read(1));
        Assert.Equal(0x00, ikbd.Read(1));
        Assert.Equal(0x00, ikbd.Read(1));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            ikbd.SendKey(0x1E, true);
            _ = ikbd.Read(1);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void MfpRestorePreservesTimerPhaseAndPendingInterrupts()
    {
        var mfp = new Mfp68901();
        mfp.Reset();
        mfp.Write(4, 0x20); mfp.Write(10, 0x20); mfp.Write(0x11, 0x01); mfp.Write(0x0E, 0x50);
        mfp.Advance(123_456);
        var state = mfp.CaptureState();
        mfp.Advance(300_000);
        var expected = mfp.Acknowledge();
        mfp.RestoreState(state);
        mfp.Advance(300_000);
        Assert.Equal(expected, mfp.Acknowledge());
    }

    [Fact]
    public void IkbdResetReturnsF0AndRaisesMfpInput()
    {
        var mfp = new Mfp68901();
        var ikbd = new AtariStIkbd(mfp);
        ikbd.Write(0, 0x95); // RX interrupt enable
        ikbd.Write(1, 0x80); ikbd.Write(1, 0x01);
        Assert.Equal(0x03, ikbd.Status & 3);
        Assert.Equal(0x83, ikbd.Status);
        Assert.Equal(0xF0, ikbd.Read(1));
        Assert.Equal(0x02, ikbd.Status);
        Assert.Equal(0x10, mfp.GpipInput & 0x10);
    }

    [Fact]
    public void Mc6850AciaHandlesControlMasterResetAndMidiAciaRoundTripsSnapshot()
    {
        byte transmitted = 0;
        int stateChanges = 0;
        Mc6850Acia acia = new(receiveCapacity: 8, defaultReceiveData: 0xAA, onTransmit: b => transmitted = b, onStateChanged: () => stateChanges++);

        Assert.Equal(0x02, acia.Read(0));
        Assert.Equal(0xAA, acia.Read(1));

        acia.Write(0, 0x95); // RX IRQ enabled
        acia.Write(1, 0x42);
        Assert.Equal(0x42, transmitted);
        Assert.True(acia.TryEnqueue(0x55));
        Assert.Equal(0x83, acia.Read(0)); // TDRE | RDRF | IRQ
        Assert.Equal(0x55, acia.Read(1));
        Assert.Equal(0x02, acia.Read(0));

        acia.Enqueue(0x11);
        acia.Write(0, 0x03); // master reset
        Assert.Equal(0, acia.ReceiveCount);
        Assert.Equal(0x02, acia.Status);
        Assert.Equal(0xAA, acia.Read(1));
        Assert.True(stateChanges > 0);

        AtariStMidiAcia midi = new();
        Assert.Equal(0x02, midi.Read(0));
        Assert.Equal(0xFF, midi.Read(1));
        midi.Write(0, 0x95);
        midi.Write(1, 0x90);
        Assert.Equal(0x90, midi.LastTransmitted);
        AtariStMidiAciaSnapshot snap = midi.CaptureState();
        midi.Reset();
        Assert.Equal(0x00, midi.LastTransmitted);
        midi.RestoreState(snap);
        Assert.Equal(0x90, midi.LastTransmitted);
        Assert.Equal(0x95, midi.CaptureState().Control);
    }

    [Fact]
    public void StAndMsaImagesValidateAndRoundTripSectors()
    {
        var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".st");
        try
        {
            File.WriteAllBytes(temp, new byte[80 * 2 * 9 * 512]);
            var image = AtariStDiskImage.Open(temp, true);
            var sector = Enumerable.Repeat((byte)0x55, 512).ToArray();
            image.WriteSector(0, 0, 1, sector);
            var msa = image.Export(".msa");
            var msaPath = Path.ChangeExtension(temp, ".msa");
            File.WriteAllBytes(msaPath, msa);
            Assert.Equal(sector, AtariStDiskImage.Open(msaPath, false).ReadSector(0, 0, 1).ToArray());
            File.Delete(msaPath);
        }
        finally { File.Delete(temp); }
    }

    [Fact]
    public void DmaReadsSectorIntoRamAndRaisesMfpGpip5()
    {
        var (bus, _, mfp, _, dma, _) = Create();
        var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".st");
        try
        {
            var contents = new byte[80 * 2 * 9 * 512];
            Array.Fill(contents, (byte)0xA5, 0, 512);
            File.WriteAllBytes(temp, contents);
            dma.Insert(AtariStDiskImage.Open(temp, false));
            dma.ApplyPsgPort(0x04); // bit 0 low selects side 1
            Assert.Equal(1, dma.Fdc.SelectedSide);
            dma.ApplyPsgPort(0x05); // side 0 (bit 0 high), drive A selected (bit 1 low)
            Assert.Equal(0, dma.Fdc.SelectedSide);
            bus.WriteWordBigEndian(0xFF8606, 0x82, M68kFunctionCode.SupervisorData);
            bus.WriteWordBigEndian(0xFF8604, 0x0000, M68kFunctionCode.SupervisorData); // track 0
            bus.WriteWordBigEndian(0xFF8606, 0x84, M68kFunctionCode.SupervisorData);
            bus.WriteWordBigEndian(0xFF8604, 0x0001, M68kFunctionCode.SupervisorData); // sector 1
            bus.WriteByte(0xFF8609, 0x00, M68kFunctionCode.SupervisorData);
            bus.WriteByte(0xFF860B, 0x20, M68kFunctionCode.SupervisorData);
            bus.WriteByte(0xFF860D, 0x00, M68kFunctionCode.SupervisorData);
            bus.WriteWordBigEndian(0xFF8606, 0x90, M68kFunctionCode.SupervisorData);
            bus.WriteWordBigEndian(0xFF8604, 0x0001, M68kFunctionCode.SupervisorData);
            bus.WriteWordBigEndian(0xFF8606, 0x80, M68kFunctionCode.SupervisorData);
            bus.WriteWordBigEndian(0xFF8604, 0x0080, M68kFunctionCode.SupervisorData); // read sector
            dma.Advance(140_000);
            Assert.Equal(0xA5, bus.Ram[0x2000]);
            Assert.Equal(0, dma.SectorCount);
            Assert.Equal(0, mfp.GpipInput & 0x20);
        }
        finally { File.Delete(temp); }
    }

    [Fact]
    public void StoppedCpuAdvancesDevicesAndWakesForMfpVector()
    {
        var rom = new byte[AtariStProfile.TosRomBytes];
        rom[2] = 0x07; // SSP $00070000
        rom[4] = 0x00; rom[5] = 0x00; rom[6] = 0x02; rom[7] = 0x00;
        var machine = AtariStMachine.Create(AtariStProfile.All[0], rom);
        var bus = machine.Bus;
        bus.Ram[0x200] = 0x4E; bus.Ram[0x201] = 0x72; // STOP #$2000
        bus.Ram[0x202] = 0x20; bus.Ram[0x203] = 0x00;
        bus.Ram[0x11C] = 0x00; bus.Ram[0x11D] = 0x00; bus.Ram[0x11E] = 0x03; bus.Ram[0x11F] = 0x00; // MFP source 7 vector
        ((IDebuggableCpu)machine.Machine.Cpu).SetRegister("PC", 0x200);
        var stopped = machine.Machine.Run(4, CancellationToken.None);
        Assert.Equal(4, stopped.CyclesExecuted);
        Assert.True(machine.Machine.Cpu.Halted);
        var idle = machine.Machine.Run(8, CancellationToken.None);
        Assert.Equal(8, idle.CyclesExecuted);
        Assert.Equal(12, machine.Machine.TotalCpuCycles);
        machine.Mfp.Write(0x0B, 0x40);
        machine.Mfp.Write(1, 0x00); machine.Mfp.Write(4, 0x80); machine.Mfp.Write(10, 0x80);
        machine.Mfp.GpipInput = 0xDF; // GPIP5 falling edge -> MFP source 7
        bus.Advance(4);
        machine.Machine.Run(44, CancellationToken.None);
        Assert.False(machine.Machine.Cpu.Halted);
        Assert.Equal(0x300u, machine.Machine.Cpu.ProgramCounter);
    }

    [Fact]
    public void MachineSnapshotRestoresCpuRamAndDeviceClockPhase()
    {
        var rom = new byte[AtariStProfile.TosRomBytes];
        rom[2] = 0x07; rom[6] = 0x02;
        var machine = AtariStMachine.Create(AtariStProfile.All[0], rom);
        machine.Bus.Ram[0x1000] = 0x55;
        machine.Shifter.Advance(123, machine.Profile, machine.Bus.Ram);
        machine.Mfp.Advance(456);
        var snapshot = machine.Capture();
        machine.Bus.Ram[0x1000] = 0xAA;
        machine.Shifter.Advance(512, machine.Profile, machine.Bus.Ram);
        machine.Mfp.Advance(512);
        machine.Restore(snapshot);
        Assert.Equal(0x55, machine.Bus.Ram[0x1000]);
        Assert.Equal(123, machine.Shifter.LineRemainder);
        var state = machine.Mfp.CaptureState();
        machine.Mfp.Advance(1024);
        var expected = machine.Mfp.CaptureState();
        machine.Mfp.RestoreState(state);
        machine.Mfp.Advance(1024);
        Assert.Equal(expected, machine.Mfp.CaptureState());
    }

    private static (AtariStBus Bus, AtariStShifter Shifter, Mfp68901 Mfp, AtariStIkbd Ikbd, AtariStDmaFdc Dma, byte[] Rom) Create()
    {
        var rom = new byte[AtariStProfile.TosRomBytes];
        rom[0] = 0x20;
        var shifter = new AtariStShifter();
        var mfp = new Mfp68901();
        var ikbd = new AtariStIkbd(mfp);
        var dma = new AtariStDmaFdc();
        dma.AttachMfp(mfp);
        var ym = new WpfApp4.Emu.Devices.Ay.Ay38910(clockHz: 2_000_000);
        return (new AtariStBus(AtariStProfile.All[0], rom, shifter, mfp, ikbd, dma, ym), shifter, mfp, ikbd, dma, rom);
    }
}
