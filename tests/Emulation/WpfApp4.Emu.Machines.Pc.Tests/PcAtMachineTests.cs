using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcAtMachineTests
{
    private static MachineProfile AtProfile() => new(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);

    // Każda maszyna testowa ma własny katalog CMOS (bez tego zapis trafia do profilu użytkownika i testy blokują sobie plik).
    private static BuiltMachine Build(PcAtHardware? hardware = null, ReadOnlyMemory<byte>? egaBios = null) =>
        PcAtMachine.Create(AtProfile(), hardware: (hardware ?? PcAtHardware.Default) with { CmosDirectory = AtTestSupport.TempCmosDirectory() }, egaBios: egaBios);

    [Fact]
    public void Profile_ShouldBeIbmPcAt80286AtSixMhz()
    {
        Assert.Equal("ibm-pc-5170", PcAtMachine.ProfileName);
        Assert.Equal(6_000_000, PcAtMachine.ClockHz);
        Assert.Equal("80286", AtProfile().Cpu);
    }

    [Fact]
    public void CoprocessorError_RequestsIrq13UntilBoardAcknowledgement()
    {
        var built = Build();
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        var cpu = Assert.IsType<Cpu80286>(built.Machine.Cpu);
        var state = new Fpu8087State { InvalidMask = false };
        var fpu = new Fpu80287(state, bus, cpu);
        bus.AttachCoprocessor(fpu);
        state.Stack[0] = -1;
        state.SlotOccupied[0] = true;
        fpu.Execute(0xD9, 0xFA, default);
        Assert.NotEqual(0, bus.InterruptController.Slave.RequestRegister & 0x20);
        fpu.Execute(0xDB, 0xE2, default); // FNCLEX clears the NPX, not the board latch
        Assert.NotEqual(0, bus.InterruptController.Slave.RequestRegister & 0x20);
        bus.Out(0xF0, 0);
        Assert.Equal(0, bus.InterruptController.Slave.RequestRegister & 0x20);
        Assert.False(state.ErrorSummary);
    }

    [Fact]
    public void Machine_ShouldMapBiosAtResetVector_AndStart80286()
    {
        var built = Build();
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        var cpu = Assert.IsType<Cpu80286>(built.Machine.Cpu);
        Assert.IsType<EgaAdapter>(built.Devices["video"]);

        Assert.Equal(0xEA, bus.Read(0xFFFF0));
        bus.Write(0xFFFF0, 0x00);
        Assert.Equal(0xEA, bus.Read(0xFFFF0));

        built.Machine.Reset();
        built.Machine.Run(100, CancellationToken.None);
        Assert.True(cpu.Halted);
        Assert.Contains("hdc", built.Devices.Keys);
    }

    // Regresja T14.07: BIOS AT wchodzi w tryb chroniony (LGDT, LMSW PE, dalekie JMP przez selektor 0008h o bazie F0000h)
    // i dalej wykonuje kod z ROM. Bez prawdziwego BIOS-u: CS zostaje selektorem, a kod POST 85h trafia na port 80h.
    [Fact]
    public void ProtectedModeFarJump_ShouldKeepRunningRomCodeThroughSelector()
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xFF);
        byte[] reset = [0xEA, 0x00, 0x00, 0x00, 0xF0]; // JMP F000:0000
        reset.CopyTo(bios, 0xFFF0);
        byte[] start = [0x2E, 0x0F, 0x01, 0x16, 0x20, 0x01, 0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0, 0xEA, 0x20, 0x00, 0x08, 0x00]; // LGDT cs:[0120h]; MOV AX,1; LMSW AX; JMP FAR 0008:0020h
        start.CopyTo(bios, 0x0000);
        byte[] gdt = [0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0x00, 0x00, 0x0F, 0x9B, 0x00, 0x00]; // null, kod 0008h: baza F0000h, limit FFFFh
        gdt.CopyTo(bios, 0x0100);
        byte[] gdtr = [0x0F, 0x00, 0x00, 0x01, 0x0F, 0x00]; // limit 0010h, baza F0100h
        gdtr.CopyTo(bios, 0x0120);
        byte[] pmCode = [0xB0, 0x85, 0xE6, 0x80, 0xF4]; // MOV AL,85h; OUT 80h,AL; HLT
        pmCode.CopyTo(bios, 0x0020);

        var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
        var built = PcAtMachine.Create(profile, bios, hardware: PcAtHardware.Default with { CmosDirectory = AtTestSupport.TempCmosDirectory() });
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        var cpu = Assert.IsType<Cpu80286>(built.Machine.Cpu);
        built.Machine.Reset();
        built.Machine.Run(1_000, CancellationToken.None);

        Assert.True(cpu.Halted);
        Assert.Equal((ushort)0x0008, cpu.CodeSegment);
        Assert.Equal((ushort)0x0025, cpu.InstructionPointer); // za HLT (0024h)
        Assert.Equal((byte)0x85, bus.Post.LastCode);
    }

    [Fact]
    public void PitIrq0_ShouldReachThe80286ThroughTheAtPic()
    {
        var built = Build();
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        var cpu = Assert.IsType<Cpu80286>(built.Machine.Cpu);
        bus.Write(0x20, 0x34);
        bus.Write(0x21, 0x12);
        bus.Write(0x22, 0x78);
        bus.Write(0x23, 0x56);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("IP", 0x0100);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("SP", 0x1000);
        cpu.SetRegister("FLAGS", 0x0202);

        bus.InterruptController.RequestIrq(0);
        bus.Advance(1);
        cpu.Step();

        Assert.Equal(0x5678, cpu.CodeSegment);
        Assert.Equal(0x1234, cpu.InstructionPointer);
    }

    [Fact]
    public void Machine_ShouldRejectWrongCpuFamilyAndBiosSize()
    {
        var wrongCpu = new MachineProfile(PcAtMachine.ProfileName, "8086", PcAtMachine.ClockHz, [], [], []);
        Assert.Throws<ProfileException>(() => PcAtMachine.Create(wrongCpu));
        Assert.Throws<ArgumentException>(() => PcAtMachine.Create(AtProfile(), new byte[0x2000]));
    }

    [Theory]
    [InlineData(false, 0x00)]
    [InlineData(true, 0x20)]
    public void Machine_ShouldAdvertiseOnlyMountedFixedDisk(bool hardDiskInstalled, byte expectedType)
    {
        var bus = Assert.IsType<AtBus>(Build(new PcAtHardware(HardDiskInstalled: hardDiskInstalled)).Machine.Bus);

        Assert.Equal(expectedType, bus.Cmos.PeekRegister(0x12));
    }

    [Theory]
    [InlineData(false, 0x20)]
    [InlineData(true, 0x22)]
    public void Machine_ShouldAdvertiseInstalled1200KbFloppyDrives(bool driveBInstalled, byte expectedTypes)
    {
        var bus = Assert.IsType<AtBus>(Build(new PcAtHardware(DriveB: driveBInstalled)).Machine.Bus);

        Assert.Equal(expectedTypes, bus.Cmos.PeekRegister(0x10));
    }

    [Fact]
    public void DefaultEga_ShouldCaptureAn80By25TextFrame()
    {
        var bus = Assert.IsType<AtBus>(Build().Machine.Bus);
        var ega = Assert.IsType<EgaAdapter>(bus.Ega);

        bus.Write(0xB8000, (byte)'E');
        bus.Write(0xB8001, 0x1F);
        var cells = new byte[EgaAdapter.Columns * EgaAdapter.Rows];
        var attributes = new ushort[cells.Length];
        ega.CopyFrameTo(cells, attributes);

        Assert.Equal((80, 25), (EgaAdapter.Columns, EgaAdapter.Rows));
        Assert.Equal((byte)'E', cells[0]);
        Assert.Equal((ushort)0x1F, attributes[0]);
    }

    [Fact]
    public void EgaOptionRom_ShouldMapA16KiBImageAtC0000()
    {
        var egaBios = new byte[0x4000];
        egaBios[0] = 0x55;
        egaBios[1] = 0xAA;
        egaBios[2] = 0x20;
        egaBios[3] = 0xF4;
        var bus = Assert.IsType<AtBus>(Build(egaBios: egaBios).Machine.Bus);

        Assert.Equal((byte)0x55, bus.Read(0xC0000));
        Assert.Equal((byte)0xF4, bus.Read(0xC0003));
        bus.Write(0xC0003, 0x00);
        Assert.Equal((byte)0xF4, bus.Read(0xC0003));
        Assert.Equal((byte)0x00, bus.Read(0xC4000));
    }

    [Fact]
    public void ConsoleInput_ShouldReach8042AsSet2AndTranslatedSet1Taps()
    {
        var bus = Assert.IsType<AtBus>(Build().Machine.Bus);
        Assert.Equal(0xAA, bus.In(0x60));

        Assert.True(bus.KeyboardInput.TryEnqueueInput((byte)'d'));
        bus.Advance(1);
        Assert.Equal(new byte[] { 0x23, 0xF0, 0x23 }, ReadKeyboardBytes(bus, 3));

        bus.KeyboardController.Out(0x64, 0x60);
        bus.KeyboardController.Out(0x60, 0x40);
        Assert.True(bus.KeyboardInput.TryEnqueueInput((byte)'D'));
        bus.Advance(1);
        Assert.Equal(new byte[] { 0x2A, 0x20, 0xA0, 0xAA }, ReadKeyboardBytes(bus, 4));
    }

    [Fact]
    public void ConsoleInput_ShouldTranslateAnsiArrowToExtendedSet2Tap()
    {
        var bus = Assert.IsType<AtBus>(Build().Machine.Bus);
        Assert.Equal(0xAA, bus.In(0x60));

        foreach (var value in new byte[] { 0x1B, (byte)'[', (byte)'A' })
            Assert.True(bus.KeyboardInput.TryEnqueueInput(value));
        bus.Advance(1);

        Assert.Equal(new byte[] { 0xE0, 0x75, 0xE0, 0xF0, 0x75 }, ReadKeyboardBytes(bus, 5));
    }

    [Fact]
    public void ConsoleInput_ShouldSendHeldKeyStateFramesAsMakeAndBreak()
    {
        var bus = Assert.IsType<AtBus>(Build().Machine.Bus);
        Assert.Equal(0xAA, bus.In(0x60));

        // ESC ] flagi kod: flagi bit0 = wciśnięty, bit1 = prefiks E0 (strzałka w prawo: make, potem break)
        foreach (var value in new byte[] { 0x1B, (byte)']', 0x03, 0x75, 0x1B, (byte)']', 0x02, 0x75 })
            Assert.True(bus.KeyboardInput.TryEnqueueInput(value));
        bus.Advance(1);

        Assert.Equal(new byte[] { 0xE0, 0x75, 0xE0, 0xF0, 0x75 }, ReadKeyboardBytes(bus, 5));
    }

    private static byte[] ReadKeyboardBytes(AtBus bus, int count)
    {
        var result = new byte[count];
        // kolejne bajty klawiatury wchodzą do bufora po odstępie, więc czas musi płynąć przed każdym odczytem
        for (var index = 0; index < count; index++)
        {
            bus.Advance(10_000);
            result[index] = bus.In(0x60);
        }
        return result;
    }
}
