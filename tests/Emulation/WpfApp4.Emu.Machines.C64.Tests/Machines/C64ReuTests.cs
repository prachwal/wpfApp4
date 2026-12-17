using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Devices;

namespace WpfApp4.Emu.Tests.Machines;

/// <summary>REU 1700/1764/1750: rejestry REC w IO2 i transfery DMA (stash, fetch, swap, verify), osobno i na obu magistralach C64.</summary>
public sealed class C64ReuTests
{
    private const byte Stash = 0x90, Fetch = 0x91, Swap = 0x92, Verify = 0x93; // execute + bez wyzwalania zapisem do $FF00

    private sealed class FakeRam
    {
        public readonly byte[] Bytes = new byte[0x10000];
        public ReuCartridge Attach(ReuCartridge reu)
        {
            reu.AttachRam(address => Bytes[address], (address, value) => Bytes[address] = value);
            return reu;
        }
    }

    private static void Program(ReuCartridge reu, ushort c64, ushort reuAddress, byte bank, ushort length, byte control = 0)
    {
        reu.WriteIo2(0x02, (byte)c64);
        reu.WriteIo2(0x03, (byte)(c64 >> 8));
        reu.WriteIo2(0x04, (byte)reuAddress);
        reu.WriteIo2(0x05, (byte)(reuAddress >> 8));
        reu.WriteIo2(0x06, bank);
        reu.WriteIo2(0x07, (byte)length);
        reu.WriteIo2(0x08, (byte)(length >> 8));
        reu.WriteIo2(0x0A, control);
    }

    [Theory]
    [InlineData(128)]
    [InlineData(256)]
    [InlineData(512)]
    [InlineData(16384)]
    public void Constructor_ShouldAcceptTheSupportedSizes(int sizeKb)
    {
        var reu = new ReuCartridge(sizeKb);

        Assert.Equal(sizeKb, reu.SizeKb);
        Assert.Equal(sizeKb * 1024, reu.Memory.Length);
        Assert.Equal($"REU {sizeKb} KB", reu.Name);
        Assert.False(reu.Game);
        Assert.False(reu.Exrom);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(300)]
    public void Constructor_ShouldRejectOtherSizes(int sizeKb) => Assert.Throws<ArgumentOutOfRangeException>(() => new ReuCartridge(sizeKb));

    [Fact]
    public void StashThenFetch_ShouldCopyRamThroughTheReuAndBack()
    {
        var ram = new FakeRam();
        var reu = ram.Attach(new ReuCartridge(512));
        for (var i = 0; i < 256; i++) ram.Bytes[0x2000 + i] = (byte)(i ^ 0x5A);

        Program(reu, 0x2000, 0x0100, bank: 2, length: 256);
        reu.WriteIo2(0x01, Stash);
        Array.Clear(ram.Bytes, 0x2000, 256);
        Program(reu, 0x3000, 0x0100, bank: 2, length: 256);
        reu.WriteIo2(0x01, Fetch);

        for (var i = 0; i < 256; i++) Assert.Equal((byte)(i ^ 0x5A), ram.Bytes[0x3000 + i]);
        Assert.Equal((byte)0x5A, reu.Memory[(2 << 16) + 0x0100]);
    }

    [Fact]
    public void Swap_ShouldExchangeRamAndReu()
    {
        var ram = new FakeRam();
        var reu = ram.Attach(new ReuCartridge(256));
        ram.Bytes[0x4000] = 0x11;
        ram.Bytes[0x4001] = 0x22;
        Program(reu, 0x4000, 0, bank: 0, length: 2);
        reu.WriteIo2(0x01, Stash);
        ram.Bytes[0x4000] = 0xAA;
        ram.Bytes[0x4001] = 0xBB;

        Program(reu, 0x4000, 0, bank: 0, length: 2);
        reu.WriteIo2(0x01, Swap);

        Assert.Equal((byte)0x11, ram.Bytes[0x4000]);
        Assert.Equal((byte)0x22, ram.Bytes[0x4001]);
        Assert.Equal((byte)0xAA, reu.Memory[0]);
        Assert.Equal((byte)0xBB, reu.Memory[1]);
    }

    [Fact]
    public void Verify_ShouldSetEndOfBlockWhenEqualAndFaultWhenDifferent()
    {
        var ram = new FakeRam();
        var reu = ram.Attach(new ReuCartridge(256));
        for (var i = 0; i < 16; i++) ram.Bytes[0x5000 + i] = (byte)i;
        Program(reu, 0x5000, 0, 0, 16);
        reu.WriteIo2(0x01, Stash);

        Program(reu, 0x5000, 0, 0, 16);
        reu.WriteIo2(0x01, Verify);
        Assert.Equal(0x40, reu.ReadIo2(0x00) & 0x60);       // koniec bloku, bez błędu

        ram.Bytes[0x5005] = 0xEE;
        Program(reu, 0x5000, 0, 0, 16);
        reu.WriteIo2(0x01, Verify);
        Assert.Equal(0x20, reu.ReadIo2(0x00) & 0x60);       // błąd, bez końca bloku
        Assert.Equal(0x06, reu.ReadIo2(0x02));              // transfer zatrzymał się za pierwszą różnicą (adres C64 = $5006)
        Assert.Equal(0x50, reu.ReadIo2(0x03));
        Assert.Equal(10, reu.ReadIo2(0x07));                // pozostało 10 bajtów
    }

    [Fact]
    public void StatusRead_ShouldClearFlagsAndReportTheSizeBit()
    {
        var ram = new FakeRam();
        var small = ram.Attach(new ReuCartridge(128));
        var big = ram.Attach(new ReuCartridge(512));
        Program(big, 0, 0, 0, 1);
        big.WriteIo2(0x01, Stash);

        Assert.Equal(0x50, big.ReadIo2(0x00));      // koniec bloku + bit rozmiaru (256 KB i więcej)
        Assert.Equal(0x10, big.ReadIo2(0x00));      // odczyt skasował flagi
        Assert.Equal(0x00, small.ReadIo2(0x00));    // 1700 (128 KB) nie ustawia bitu rozmiaru
    }

    [Fact]
    public void Transfer_ShouldAdvanceAddressesAndLeaveLengthOne_UnlessAutoload()
    {
        var ram = new FakeRam();
        var reu = ram.Attach(new ReuCartridge(256));
        Program(reu, 0x1000, 0x0200, bank: 1, length: 0x20);
        reu.WriteIo2(0x01, Stash);

        Assert.Equal(0x20, reu.ReadIo2(0x02));
        Assert.Equal(0x10, reu.ReadIo2(0x03));
        Assert.Equal(0x20, reu.ReadIo2(0x04));
        Assert.Equal(0x02, reu.ReadIo2(0x05));
        Assert.Equal(1, reu.ReadIo2(0x07));

        Program(reu, 0x1000, 0x0200, bank: 1, length: 0x20);
        reu.WriteIo2(0x01, (byte)(Stash | 0x20));    // autoload: rejestry zostają jak zaprogramowano
        Assert.Equal(0x00, reu.ReadIo2(0x02));
        Assert.Equal(0x10, reu.ReadIo2(0x03));
        Assert.Equal(0x20, reu.ReadIo2(0x07));
    }

    [Fact]
    public void FixedAddresses_ShouldRepeatOneByte()
    {
        var ram = new FakeRam();
        var reu = ram.Attach(new ReuCartridge(256));
        ram.Bytes[0x6000] = 0x77;
        Program(reu, 0x6000, 0x0010, 0, length: 8, control: 0x80);          // stały adres C64: osiem razy ten sam bajt
        reu.WriteIo2(0x01, Stash);
        for (var i = 0; i < 8; i++) Assert.Equal((byte)0x77, reu.Memory[0x10 + i]);

        Program(reu, 0x7000, 0x0010, 0, length: 8, control: 0x40);          // stały adres REU: osiem razy ten sam bajt do RAM
        reu.WriteIo2(0x01, Fetch);
        Assert.Equal((byte)0x77, ram.Bytes[0x7007]);
        Assert.Equal(0x10, reu.ReadIo2(0x04));                             // adres REU się nie zmienił
    }

    [Fact]
    public void LengthZero_ShouldTransferSixtyFourKilobytesAndReuAddressesWrap()
    {
        var ram = new FakeRam();
        var reu = ram.Attach(new ReuCartridge(128));                        // 128 KB: banki zawijają się po 2
        for (var i = 0; i < 0x10000; i++) ram.Bytes[i] = (byte)(i * 7);
        Program(reu, 0, 0, bank: 1, length: 0);                             // pół pamięci REU, od banku 1

        reu.WriteIo2(0x01, Stash);

        Assert.Equal((byte)(0 * 7), reu.Memory[1 << 16]);
        Assert.Equal((byte)((0xFFFF * 7) & 0xFF), reu.Memory[(1 << 16) + 0xFFFF]);
        Assert.Equal(1, reu.ReadIo2(0x07));
        Program(reu, 0, 0, bank: 3, length: 1);                             // bank 3 w 128 KB = bank 1
        ram.Bytes[0] = 0;
        reu.WriteIo2(0x01, Fetch);
        Assert.Equal((byte)0, ram.Bytes[0]);                                // bajt 0 zapisany wyżej to 0*7 = 0
    }

    [Fact]
    public void Interrupts_ShouldFollowTheMaskAndClearOnStatusRead()
    {
        var ram = new FakeRam();
        var reu = ram.Attach(new ReuCartridge(256));
        Program(reu, 0, 0, 0, 1);

        reu.WriteIo2(0x01, Stash);
        Assert.False(reu.Irq);                                              // maska wyłączona

        reu.WriteIo2(0x09, 0xC0);                                           // przerwanie włączone + koniec bloku
        Program(reu, 0, 0, 0, 1);
        reu.WriteIo2(0x01, Stash);
        Assert.True(reu.Irq);
        Assert.Equal(0xD0, reu.ReadIo2(0x00));                              // IRQ + koniec bloku + rozmiar
        Assert.False(reu.Irq);

        reu.WriteIo2(0x09, 0xA0);                                           // tylko błąd weryfikacji
        Program(reu, 0, 0, 0, 1);
        reu.WriteIo2(0x01, Stash);
        Assert.False(reu.Irq);                                              // koniec bloku nie jest odmaskowany
    }

    [Fact]
    public void RegistersShouldReadBackWithUnusedBitsSet()
    {
        var reu = new FakeRam().Attach(new ReuCartridge(256));
        reu.WriteIo2(0x06, 0x02);
        reu.WriteIo2(0x09, 0x40);
        reu.WriteIo2(0x0A, 0x80);

        Assert.Equal(0xFA, reu.ReadIo2(0x06));
        Assert.Equal(0x5F, reu.ReadIo2(0x09));
        Assert.Equal(0xBF, reu.ReadIo2(0x0A));
        Assert.Equal(0xFF, reu.ReadIo2(0x0B));      // poza oknem REC
    }

    [Fact]
    public void CommandWithoutNoFf00_ShouldExecuteAfterWriteToFf00()
    {
        var ram = new FakeRam();
        var reu = ram.Attach(new ReuCartridge(256));
        ram.Bytes[0x100] = 0x42;
        Program(reu, 0x100, 0, 0, 1);

        reu.WriteIo2(0x01, 0x80);                   // execute z wyzwalaniem zapisem do $FF00

        Assert.True(reu.WaitingForFf00);
        Assert.Equal((byte)0, reu.Memory[0]);
        reu.WriteFf00(0x55);
        Assert.False(reu.WaitingForFf00);
        Assert.Equal((byte)0x42, reu.Memory[0]);
    }

    [Fact]
    public void Reu_ShouldExecutePendingCommandOnBusWriteToFf00()
    {
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms());
        var bus = built.Machine.Bus;
        var reu = new ReuCartridge(256);
        ((IC64ExpansionPort)bus).Insert(reu);
        bus.Write(0x2000, 0x42);
        bus.Write(0xDF02, 0x00); bus.Write(0xDF03, 0x20);
        bus.Write(0xDF04, 0x00); bus.Write(0xDF05, 0x00);
        bus.Write(0xDF07, 1); bus.Write(0xDF08, 0);
        bus.Write(0xDF01, 0x80);

        Assert.True(reu.WaitingForFf00);
        bus.Write(0xFF00, 0xA5);

        Assert.False(reu.WaitingForFf00);
        Assert.Equal((byte)0x42, reu.Memory[0]);
    }

    [Fact]
    public void Reu_Dma_ShouldAddOneCpuStallCyclePerTransferredByte()
    {
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms());
        var bus = built.Machine.Bus;
        var reu = new ReuCartridge(256);
        ((IC64ExpansionPort)bus).Insert(reu);
        built.Machine.Cpu.Step(); // obsłuż impuls /RESET po włożeniu kartridża

        bus.Write(0x2000, 0xEA); // NOP, 2 cykle CPU
        bus.Write(0x2001, 0xEA);
        bus.Write(0x2100, 0x11);
        bus.Write(0x2101, 0x22);
        bus.Write(0xDF02, 0x00); bus.Write(0xDF03, 0x21);
        bus.Write(0xDF07, 2); bus.Write(0xDF08, 0);
        bus.Write(0xDF01, Stash);
        var cpu = Assert.IsAssignableFrom<IDebuggableCpu>(built.Machine.Cpu);
        cpu.SetRegister("PC", 0x2000);
        var before = cpu.TotalCycles;

        cpu.Step();

        Assert.Equal(4, cpu.TotalCycles - before);
        Assert.Equal((byte)0x11, reu.Memory[0]);
        Assert.Equal((byte)0x22, reu.Memory[1]);
    }

    [Fact]
    public void Reu_Dma256Bytes_ShouldSteal256CpuCycles()
    {
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms());
        var bus = built.Machine.Bus;
        var reu = new ReuCartridge(256);
        ((IC64ExpansionPort)bus).Insert(reu);
        built.Machine.Cpu.Step();
        bus.Write(0x2000, 0xEA);
        for (var i = 0; i < 256; i++) bus.Write((uint)(0x2100 + i), (byte)i);
        bus.Write(0xDF02, 0x00); bus.Write(0xDF03, 0x21);
        bus.Write(0xDF07, 0); bus.Write(0xDF08, 1);
        bus.Write(0xDF01, Stash);
        var cpu = Assert.IsAssignableFrom<IDebuggableCpu>(built.Machine.Cpu);
        cpu.SetRegister("PC", 0x2000);
        var before = cpu.TotalCycles;

        cpu.Step();

        Assert.Equal(258, cpu.TotalCycles - before);
        Assert.Equal((byte)0xFF, reu.Memory[255]);
    }

    [Fact]
    public void Reu_VerifyMismatch_ShouldStopDmaAfterOneByte()
    {
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms());
        var bus = built.Machine.Bus;
        var reu = new ReuCartridge(256);
        ((IC64ExpansionPort)bus).Insert(reu);
        built.Machine.Cpu.Step();
        bus.Write(0x2000, 0xEA);
        bus.Write(0x2100, 0x01); // REU RAM starts at zero, so verification fails immediately
        bus.Write(0xDF02, 0x00); bus.Write(0xDF03, 0x21);
        bus.Write(0xDF07, 0); bus.Write(0xDF08, 1);
        bus.Write(0xDF01, Verify);
        var cpu = Assert.IsAssignableFrom<IDebuggableCpu>(built.Machine.Cpu);
        cpu.SetRegister("PC", 0x2000);
        var before = cpu.TotalCycles;

        cpu.Step();

        Assert.Equal(3, cpu.TotalCycles - before);
        Assert.Equal(0x20, bus.Read(0xDF00) & 0x20);
    }

    [Theory]
    [InlineData(TvStandard.Pal)]
    [InlineData(TvStandard.Ntsc)]
    public void Reu_ShouldTransferThroughTheBusIo2WindowOnCycleMachine(TvStandard region)
    {
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(), region: region);
        var bus = built.Machine.Bus;
        var reu = new ReuCartridge(512);
        ((IC64ExpansionPort)bus).Insert(reu);

        for (var i = 0; i < 32; i++) bus.Write((uint)(0x2000 + i), (byte)(0xA0 + i));
        void Reg(int offset, byte value) => bus.Write((uint)(0xDF00 + offset), value);
        Reg(0x02, 0x00); Reg(0x03, 0x20); Reg(0x04, 0x00); Reg(0x05, 0x00); Reg(0x06, 0x03); Reg(0x07, 32); Reg(0x08, 0);
        Reg(0x01, Stash);
        for (var i = 0; i < 32; i++) bus.Write((uint)(0x2000 + i), 0);
        Reg(0x02, 0x00); Reg(0x03, 0x30); Reg(0x04, 0x00); Reg(0x05, 0x00); Reg(0x06, 0x03); Reg(0x07, 32); Reg(0x08, 0);
        Reg(0x01, Fetch);

        for (var i = 0; i < 32; i++) Assert.Equal((byte)(0xA0 + i), bus.Read((uint)(0x3000 + i)));
        Assert.Equal((byte)0xA0, reu.Memory[3 << 16]);
        Assert.Equal(0x50, bus.Read(0xDF00));                      // koniec bloku + bit rozmiaru, widoczne przez magistralę
    }

    [Fact]
    public void Reu_ShouldRaiseTheCartridgeIrqLineOnTheBus()
    {
        var bus = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms()).Machine.Bus;
        var port = (IC64ExpansionPort)bus;
        port.Insert(new ReuCartridge(256));
        bus.Write(0xDF09, 0xC0);
        bus.Write(0xDF07, 1);
        bus.Write(0xDF08, 0);

        bus.Write(0xDF01, Stash);

        Assert.True(port.Cartridge!.Irq);
        Assert.True(Assert.IsType<C64CycleBus>(bus).CartridgeIrq);
    }

    [Fact]
    public void Reu1700_ShouldExposeStatusWithoutThe256KbSizeBitOnTheBus()
    {
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms());
        var bus = built.Machine.Bus;
        var reu = new ReuCartridge(128);
        ((IC64ExpansionPort)bus).Insert(reu);
        bus.Write(0x2100, 0x42);
        bus.Write(0xDF02, 0x00); bus.Write(0xDF03, 0x21);
        bus.Write(0xDF07, 1); bus.Write(0xDF08, 0);
        bus.Write(0xDF01, Stash);

        Assert.Equal(0x40, bus.Read(0xDF00) & 0x50); // 1700: koniec bloku bez bitu rozmiaru 256 KB+
    }

    [Fact]
    public void CaptureAndRestoreState_ShouldRoundTripRegistersAndRamBuffer()
    {
        var ram = new FakeRam();
        var source = ram.Attach(new ReuCartridge(256));
        ram.Bytes[0x3000] = 0xAB;
        ram.Bytes[0x3001] = 0xCD;
        Program(source, 0x3000, 0x0400, bank: 2, length: 2, control: 0x80);
        source.WriteIo2(0x09, 0xC0);
        source.WriteIo2(0x01, Stash);

        Program(source, 0x4567, 0x0890, bank: 1, length: 0x0024, control: 0x40);
        source.WriteIo2(0x01, 0x81); // pending $FF00 trigger

        ReuCartridgeState captured = source.CaptureState();
        var target = new FakeRam().Attach(new ReuCartridge(256));
        target.RestoreState(captured);

        ReuCartridgeState restored = target.CaptureState();
        Assert.Equal(captured.SizeKb, restored.SizeKb);
        Assert.Equal(captured.Status, restored.Status);
        Assert.Equal(captured.Command, restored.Command);
        Assert.Equal(captured.C64Address, restored.C64Address);
        Assert.Equal(captured.ReuAddress, restored.ReuAddress);
        Assert.Equal(captured.Bank, restored.Bank);
        Assert.Equal(captured.Length, restored.Length);
        Assert.Equal(captured.Mask, restored.Mask);
        Assert.Equal(captured.Control, restored.Control);
        Assert.Equal(captured.WaitingForFf00, restored.WaitingForFf00);
        Assert.Equal(captured.DmaCycles, restored.DmaCycles);
        Assert.Equal((byte)0xAB, target.Memory[(2 << 16) + 0x0400]);
        Assert.True(target.WaitingForFf00);
    }

    [Fact]
    public void ValidateState_ShouldRejectWrongSizeOrNegativeDmaCycles()
    {
        var reu128 = new ReuCartridge(128);
        var reu256 = new ReuCartridge(256);
        ReuCartridgeState state256 = reu256.CaptureState();

        Assert.Throws<ArgumentException>(() => reu128.RestoreState(state256));
        Assert.Throws<ArgumentException>(() => reu256.RestoreState(state256 with { DmaCycles = -1 }));
        Assert.Throws<ArgumentException>(() => reu256.RestoreState(state256 with { Version = 99 }));
    }
}
