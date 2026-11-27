using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Chips.C64.VicII;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Devices.VicII;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Devices;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class C64Tests
{
    [Fact]
    public void CycleMachine_NtscUses6567R8FrameTimingAndClock()
    {
        var built = C64CycleMachine.Create(C64Machine.CreateTestRoms(), region: TvStandard.Ntsc);
        var bus = (C64CycleBus)built.Machine.Bus;

        Assert.Equal(C64Machine.NtscClockHz, built.Machine.Timing.CpuClockHz);
        Assert.Equal(C64Machine.NtscClockHz, ((Mos6581Sid)built.Devices["sid"]).ClockHz);
        built.Machine.Run(2L * C64VicIITimingProfile.Ntsc6567R8.TotalCyclesPerFrame, CancellationToken.None);

        Assert.InRange(bus.Read(0xD012), (byte)0, (byte)15);
        Assert.Equal((C64VicIIFrameRenderer.VisibleWidth, 235), bus.RasterSize);
    }

    [Fact]
    public void SidModelSetting_IsPassedToLegacyAndCycleMachines()
    {
        var legacy = C64Machine.Create(C64Machine.CreateTestRoms(), sidModel: SidModel.Mos8580);
        var cycle = C64CycleMachine.Create(C64Machine.CreateTestRoms(), sidModel: SidModel.Mos8580);

        Assert.Equal(SidModel.Mos8580, ((Mos6581Sid)legacy.Devices["sid"]).Model);
        Assert.Equal(SidModel.Mos8580, ((Mos6581Sid)cycle.Devices["sid"]).Model);
    }

    [Theory]
    [InlineData(0xD420, false)]
    [InlineData(0xD500, false)]
    [InlineData(0xDE00, false)]
    [InlineData(0xD420, true)]
    [InlineData(0xD500, true)]
    [InlineData(0xDE00, true)]
    public void SecondSid_MapsEachSupportedAddressAndMixesItsAudio(int address, bool cycle)
    {
        var built = cycle
            ? C64CycleMachine.Create(C64Machine.CreateTestRoms(), sidModel: SidModel.Mos8580, secondSidAddress: (ushort)address)
            : C64Machine.Create(C64Machine.CreateTestRoms(), sidModel: SidModel.Mos8580, secondSidAddress: (ushort)address);
        var bus = built.Machine.Bus;
        var firstSid = (Mos6581Sid)built.Devices["sid"];
        var secondSid = (Mos6581Sid)built.Devices["sid2"];

        bus.Write((uint)(address + 0x00), 0x00);
        bus.Write((uint)(address + 0x01), 0x20);
        bus.Write((uint)(address + 0x05), 0x00);
        bus.Write((uint)(address + 0x06), 0xF0);
        bus.Write((uint)(address + 0x18), 0x0F);
        bus.Write((uint)(address + 0x04), 0x21);
        ((IDevice)bus).Advance(C64Machine.PalClockHz / 10);

        var samples = new short[4_410];
        var sampleCount = ((IAudioStreamSource)bus).ReadSamples(samples);
        Assert.Equal((byte)0, firstSid.RawRegister(0x04));
        Assert.Equal((byte)0x21, secondSid.RawRegister(0x04));
        var mixedSamples = samples.AsSpan(0, sampleCount).ToArray();
        Assert.True(mixedSamples.Distinct().Count() > 1);
        Assert.Contains(mixedSamples, static sample => sample != 0);
    }

    [Theory]
    [InlineData(0, false, false, false, 0x11, 0x22, 0x33)]
    [InlineData(1, true, false, false, 0x11, 0xCC, 0x33)]
    [InlineData(2, false, true, false, 0x11, 0xCC, 0xBB)]
    [InlineData(3, true, true, false, 0xAA, 0xCC, 0xBB)]
    [InlineData(4, false, false, true, 0x11, 0x22, 0x33)]
    [InlineData(5, true, false, true, 0x11, 0x00, 0x33)]
    [InlineData(6, false, true, true, 0x11, 0x00, 0xBB)]
    [InlineData(7, true, true, true, 0xAA, 0x00, 0xBB)]
    public void C64Banking_ShouldSelectRamBasicKernalByPortBits(byte pins, bool loram, bool hiram, bool charen,
        byte basicValue, byte ioValue, byte kernalValue)
    {
        var roms = new C64RomSet(Enumerable.Repeat((byte)0xAA, C64RomSet.BasicSize).ToArray(),
            Enumerable.Repeat((byte)0xBB, C64RomSet.KernalSize).ToArray(),
            Enumerable.Repeat((byte)0xCC, C64RomSet.ChargenSize).ToArray());
        var built = C64Machine.Create(roms);
        var bus = Assert.IsType<C64Banking>(built.Machine.Bus);
        bus.Write(0, 0x07);
        bus.Write(1, 0);
        bus.Write(0xA000, 0x11);
        bus.Write(0xD000, 0x22);
        bus.Write(0xE000, 0x33);
        bus.Write(1, pins);

        Assert.Equal(loram, bus.Loram);
        Assert.Equal(hiram, bus.Hiram);
        Assert.Equal(charen, bus.Charen);
        Assert.Equal(basicValue, bus.Read(0xA000));
        Assert.Equal(ioValue, bus.Read(0xD000));
        Assert.Equal(kernalValue, bus.Read(0xE000));
    }

    [Fact]
    public void C64_ShouldRunOwnRomWritingToScreenRam()
    {
        var built = C64Machine.Create(C64Machine.CreateTestRoms());
        var result = built.Machine.Run(500, CancellationToken.None);
        var display = Assert.IsAssignableFrom<IC64MachineDisplay>(built.Machine.Bus);

        Assert.Equal(StopReason.BudgetReached, result.Reason);
        Assert.Equal(new byte[] { 0x08, 0x05, 0x0C, 0x0C, 0x0F }, display.TextCells[..5].ToArray());
        Assert.Equal(1, display.Colors[0]);
        Assert.Equal(2, display.BorderColor);
        Assert.Equal(6, display.BackgroundColor);
    }

    [Theory]
    [InlineData(TvStandard.Pal, C64Machine.PalClockHz, 0x08, 0x00)]
    [InlineData(TvStandard.Ntsc, C64Machine.NtscClockHz, 0x00, 0x01)]
    public void C64_ShouldDriveTodClockFromMachineCycles(TvStandard region, int clockHz, byte expectedTenths, byte expectedSeconds)
    {
        var built = C64Machine.Create(C64Machine.CreateTestRoms(), region);
        var bus = Assert.IsType<C64Banking>(built.Machine.Bus);
        var cia = Assert.IsType<WpfApp4.Emu.Devices.Cia6526.Cia6526>(built.Devices["cia1"]);

        bus.Advance(clockHz / 3);
        bus.Advance(clockHz / 3);
        bus.Advance(clockHz - (2 * (clockHz / 3)));

        Assert.Equal(expectedTenths, cia.Read(8));
        Assert.Equal(expectedSeconds, cia.Read(9));
    }

    [Fact]
    public void C64_ShouldBeDeterministic_WhenInputStepsMatch()
    {
        var first = C64Machine.Create(C64Machine.CreateTestRoms());
        var second = C64Machine.Create(C64Machine.CreateTestRoms());

        first.Machine.Run(500, CancellationToken.None);
        second.Machine.Run(500, CancellationToken.None);

        var firstDisplay = Assert.IsAssignableFrom<IC64MachineDisplay>(first.Machine.Bus);
        var secondDisplay = Assert.IsAssignableFrom<IC64MachineDisplay>(second.Machine.Bus);
        Assert.Equal(firstDisplay.TextCells.ToArray(), secondDisplay.TextCells.ToArray());
        Assert.Equal(firstDisplay.Colors.ToArray(), secondDisplay.Colors.ToArray());
        Assert.Equal(first.Machine.TotalCpuCycles, second.Machine.TotalCpuCycles);
    }

    [Fact]
    public void C64_ShouldHonorBadlineCpuStall()
    {
        byte[] loop = [0xEE, 0x00, 0x02, 0xD0, 0x03, 0xEE, 0x01, 0x02, 0x4C, 0x00, 0xE0];
        var screenOff = C64Machine.Create(C64Machine.CreateTestRoms(loop));
        var screenOn = C64Machine.Create(C64Machine.CreateTestRoms(loop));
        screenOn.Machine.Bus.Write(0xD011, 0x10);
        var frameCycles = VicII.CyclesPerLine * VicII.PalRasterLines;

        screenOff.Machine.Run(frameCycles, CancellationToken.None);
        screenOn.Machine.Run(frameCycles, CancellationToken.None);

        var screenOffCount = screenOff.Machine.Bus.Read(0x0200) | (screenOff.Machine.Bus.Read(0x0201) << 8);
        var screenOnCount = screenOn.Machine.Bus.Read(0x0200) | (screenOn.Machine.Bus.Read(0x0201) << 8);
        var expectedBadlineStalls = 25 * 40; // 40 VIC-owned bus cycles, cycles 15–54.
        Assert.True(screenOffCount - screenOnCount >= expectedBadlineStalls / 12 - 2,
            $"Licznik OFF={screenOffCount}, ON={screenOnCount}, oczekiwane postoje={expectedBadlineStalls} cykli.");
    }

    [Fact]
    public void C64_ShouldDeliverRasterIrq()
    {
        byte[] main = [0xA9, 0x30, 0x8D, 0x12, 0xD0, 0xA9, 0x01, 0x8D, 0x1A, 0xD0, 0x58, 0x4C, 0x0B, 0xE0];
        byte[] irq = [0xEE, 0x00, 0x02, 0xA9, 0x01, 0x8D, 0x19, 0xD0, 0x40]; // INC $0200; acknowledge; RTI
        byte[] program = new byte[0x20 + irq.Length];
        main.CopyTo(program, 0);
        irq.CopyTo(program, 0x20);
        var built = C64Machine.Create(C64Machine.CreateTestRoms(program, 0xE020));

        built.Machine.Run(2L * VicII.CyclesPerLine * VicII.PalRasterLines, CancellationToken.None);

        Assert.True(built.Machine.Bus.Read(0x0200) >= 2);
    }

    [Fact]
    public void C64_ShouldRouteCia2InterruptToNmi()
    {
        byte[] program = new byte[0x27];
        byte[] main = [
            0xA9, 0x81, 0x8D, 0x0D, 0xDD,
            0xA9, 0x02, 0x8D, 0x04, 0xDD, 0xA9, 0x00, 0x8D, 0x05, 0xDD,
            0xA9, 0x01, 0x8D, 0x0E, 0xDD, 0x58, 0x4C, 0x14, 0xE0];
        byte[] nmi = [0xEE, 0x01, 0x02, 0xAD, 0x0D, 0xDD, 0x40];
        main.CopyTo(program, 0);
        nmi.CopyTo(program, 0x1E);
        var built = C64Machine.Create(C64Machine.CreateTestRoms(program, nmiVector: 0xE01E));

        built.Machine.Run(10_000, CancellationToken.None);

        Assert.True(built.Machine.Bus.Read(0x0201) > 0);
    }

    [Theory]
    [InlineData((byte)'A', 0xFD, 0xFB)]
    [InlineData((byte)'Q', 0x7F, 0xBF)]
    public void C64Keyboard_ShouldBeScannedViaCia1(byte key, byte selectedRow, byte expectedColumns)
    {
        byte[] program = [
            0xA9, 0xFF, 0x8D, 0x02, 0xDC,
            0xA9, selectedRow, 0x8D, 0x00, 0xDC,
            0xAD, 0x01, 0xDC, 0x8D, 0x00, 0x02,
            0x4C, 0x10, 0xE0];
        var built = C64Machine.Create(C64Machine.CreateTestRoms(program));
        var keyboard = Assert.IsType<C64Keyboard>(built.Devices["keyboard"]);
        var bus = Assert.IsType<C64Banking>(built.Machine.Bus);
        Assert.True(keyboard.TryEnqueueInput(key));
        built.Machine.Run(100, CancellationToken.None);

        Assert.Equal(expectedColumns, bus.Read(0x0200));
    }

    [Fact]
    public void C64Keyboard_ShouldParseCompleteCsiParameter_ForHome()
    {
        var keyboard = new C64Keyboard();
        foreach (var value in new byte[] { 0x1B, (byte)'[', (byte)'1', (byte)'2', (byte)'~' })
            Assert.True(keyboard.TryEnqueueInput(value));

        keyboard.Advance(1);

        Assert.Equal((byte)0xFF, keyboard.ReadColumns(0xBF));
    }

    [Fact]
    public void C64Ntsc_ShouldUseNtscVicRasterTiming()
    {
        var built = C64Machine.Create(C64Machine.CreateTestRoms(), TvStandard.Ntsc);
        var vic = Assert.IsType<VicII>(built.Devices["vic"]);

        Assert.Equal(C64Machine.NtscClockHz, built.Machine.Timing.CpuClockHz);
        Assert.IsType<C64Banking>(built.Machine.Bus).Advance(VicII.NtscCyclesPerLine * VicII.NtscRasterLines);

        Assert.Equal(0, vic.RasterLine);
        Assert.Equal(0, vic.RasterCycle);
    }

    [Fact]
    public void Sid_ShouldBeClockedByBusAndExposePcmOutput()
    {
        var built = C64Machine.Create(C64Machine.CreateTestRoms());
        var bus = Assert.IsType<C64Banking>(built.Machine.Bus);
        var sid = Assert.IsType<Mos6581Sid>(built.Devices["sid"]);
        var frequency = sid.FrequencyForHz(440);
        sid.Write(0x00, (byte)frequency);
        sid.Write(0x01, (byte)(frequency >> 8));
        sid.Write(0x04, 0x21);
        sid.Write(0x05, 0x00);
        sid.Write(0x06, 0xF0);
        sid.Write(0x18, 0x0F);

        bus.Advance(C64Machine.PalClockHz / 10);

        var samples = new short[8192];
        Assert.InRange(sid.ReadSamples(samples), 4_400, 4_420);
        Assert.Contains(samples, static sample => sample != 0);
    }

    [Fact]
    public void Joystick_ShouldPullCia1PortLinesLowAndStayIndependentPerPort()
    {
        var built = C64Machine.Create(C64Machine.CreateTestRoms());
        var bus = built.Machine.Bus;
        var joystick = Assert.IsAssignableFrom<IJoystickInput>(bus);

        Assert.Equal(2, joystick.JoystickPorts);
        Assert.Equal(0xFF, bus.Read(0xDC00)); // nic nie wciśnięte
        joystick.SetJoystick(2, JoystickButtons.Up | JoystickButtons.Fire);

        Assert.Equal(0xFF & ~0x11, bus.Read(0xDC00)); // port 2 = CIA1 port A, bity 0 (góra) i 4 (ogień) w dół
        Assert.Equal(0xFF, bus.Read(0xDC01));         // port 1 nietknięty
        joystick.SetJoystick(1, JoystickButtons.Left);
        Assert.Equal(0xFF & ~0x04, bus.Read(0xDC01));
        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, joystick.GetJoystick(2));
        joystick.SetJoystick(2, JoystickButtons.None);
        Assert.Equal(0xFF, bus.Read(0xDC00));
        Assert.Throws<ArgumentOutOfRangeException>(() => joystick.SetJoystick(3, JoystickButtons.Up));
    }

    [Fact]
    public void Joystick_ShouldPullDownPinsEvenWhenPortIsConfiguredAsOutput()
    {
        var built = C64Machine.Create(C64Machine.CreateTestRoms());
        var bus = built.Machine.Bus;
        bus.Write(0xDC02, 0xFF); // DDR A = wyjścia (tak ustawia KERNAL przy skanowaniu klawiatury)
        bus.Write(0xDC00, 0x7F); // kolumna 7
        Assert.Equal(0x7F, bus.Read(0xDC00));
        ((IJoystickInput)bus).SetJoystick(2, JoystickButtons.Up | JoystickButtons.Fire);
        Assert.Equal(0x7F & ~0x11, bus.Read(0xDC00)); // joystick wciąga linie 0 i 4 do masy mimo wyjścia
    }
}
