using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Cpu.Mos6502;

namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2SuperSerialCardTests
{
    [Fact]
    public void SilentypeSlotOneAndSerialSlotTwoShareC800WithCfffRelease()
    {
        byte[] silentypeRom = Enumerable.Range(0, Apple2SilentypeCard.RomLength).Select(value => (byte)(value ^ 0xA5)).ToArray();
        silentypeRom[0] = 0x2C;
        byte[] serialRom = Enumerable.Range(0, Apple2SuperSerialCard.RomLength).Select(value => (byte)(value ^ 0x5A)).ToArray();
        Apple2ExpansionBus bus = new();
        bus.Insert(Apple2SilentypeCard.Slot, new Apple2SilentypeCard(silentypeRom));
        bus.Insert(Apple2SuperSerialCard.Slot, new Apple2SuperSerialCard(new SerialHostEndpoint(), serialRom));

        Assert.Equal(silentypeRom[0], bus.Read(0xC100));
        Assert.Equal(silentypeRom[0], bus.Read(0xC800));
        bus.Write(0xCFFF, 0x37);
        Assert.Equal(0xFF, bus.Read(0xC800));
        Assert.Equal(silentypeRom[0], bus.Read(0xC100));
        Assert.Equal(0x37, bus.Read(0xCFFF));
        Assert.Equal(0xFF, bus.Read(0xC800));

        Assert.Equal(serialRom[0x700], bus.Read(0xC200));
        Assert.Equal(serialRom[0], bus.Read(0xC800));
        Assert.Equal(serialRom[0x7FF], bus.Read(0xCFFF));
        Assert.Equal(0xFF, bus.Read(0xC800));
    }

    [Fact]
    public void SilentypeRejectsNonTwoKilobyteFirmware()
    {
        Assert.Throws<ArgumentException>(() => new Apple2SilentypeCard(new byte[256]));
    }

    [Fact]
    public void SilentypeBufferIsWritableOnlyInItsWindowAndSurvivesSnapshot()
    {
        Apple2ExpansionBus expansions = new();
        expansions.Insert(1, new Apple2SilentypeCard(new byte[Apple2SilentypeCard.RomLength]));
        Apple2Bus bus = new(new byte[Apple2Bus.RomLength], expansions);
        _ = bus.Read(0xC100);
        bus.Write(0xCEFF, 0x12);
        bus.Write(0xCF32, 0xA5);
        Assert.Equal(0, bus.Read(0xCEFF));
        Assert.Equal(0xA5, bus.Read(0xCF32));
        bus.Write(0xC091, 0x2C);
        Assert.Equal(0, bus.Read(0xCF32));
        bus.Write(0xC091, 0x0C);
        Assert.Equal(0xA5, bus.Read(0xCF32));
        Apple2BusState state = bus.CaptureState();
        bus.Write(0xCF32, 0x11);
        bus.RestoreState(state);
        Assert.Equal(0xA5, bus.Read(0xCF32));
        _ = bus.Read(0xCFFF);
        Assert.Equal(0xFF, bus.Read(0xCF32));
    }

    [Fact]
    public void SilentypeHeatingAndCoolingFollowElapsedCyclesAcrossRestore()
    {
        static void Send(Apple2SilentypeCard target, ushort word)
        {
            target.WriteIo(1, 0);
            for (int bit = 15; bit >= 0; bit--) target.WriteIo(1, (byte)(2 | ((word >> bit) & 1)));
            target.WriteIo(1, 0x10);
        }
        Apple2SilentypeCard card = new(new byte[Apple2SilentypeCard.RomLength]);
        Send(card, 0x0200);
        card.Advance(180);
        Apple2SilentypeCard restored = new(new byte[Apple2SilentypeCard.RomLength]);
        restored.RestoreState(card.CaptureState());
        foreach (Apple2SilentypeCard device in new[] { card, restored })
        {
            Send(device, 0);
            double heated = 180 * (1_000_000.0 / Apple2Machine.ClockHz) / 350;
            Assert.Equal(heated, device.CaptureState().Temperatures[0], 10);
            device.Advance(50);
            Send(device, 0);
            double cooled = heated - 50 * (1_000_000.0 / Apple2Machine.ClockHz) / 200;
            Assert.Equal(cooled, device.CaptureState().Temperatures[0], 10);
        }
    }

    [Fact]
    public void SilentypeShiftsHeadBitsMovesAndRestoresPaper()
    {
        Apple2SilentypeCard card = new(new byte[Apple2SilentypeCard.RomLength]);
        card.RestoreState(card.CaptureState() with { X = 0 });
        Assert.Equal(0x80, card.ReadIo(4));
        static void Send(Apple2SilentypeCard target, ushort word)
        {
            target.WriteIo(1, 0);
            for (int bit = 15; bit >= 0; bit--)
                target.WriteIo(1, (byte)(2 | ((word >> bit) & 1)));
            target.WriteIo(1, 0x10);
        }
        Send(card, 0x0203);
        card.Advance(400);
        Send(card, 0x0209);
        Assert.Equal(0, card.ReadIo(4));
        Assert.Equal(1, card.PageCount);
        Apple2SilentypeState saved = card.CaptureState();
        Assert.Equal(1, saved.X);
        Assert.Contains((byte)8, Assert.Single(saved.Pages));
        Assert.Single(card.RenderPrintout());
        card.ClearPrintout();
        card.Reset();
        card.RestoreState(saved);
        Assert.Equal(0, card.ReadIo(4));
        Assert.Single(card.RenderPrintout());
    }

    [Fact]
    public void MapsOptionalTwoKilobyteRomIntoSlotAndSharedWindows()
    {
        byte[] rom = Enumerable.Range(0, Apple2SuperSerialCard.RomLength).Select(value => (byte)value).ToArray();
        SerialHostEndpoint endpoint = new();
        Apple2SuperSerialCard card = new(endpoint, rom);
        Apple2ExpansionBus bus = new();
        bus.Insert(2, card);

        Assert.Equal(rom[0x700], bus.Read(0xC200));
        Assert.Equal(rom[0], bus.Read(0xC800));
        Assert.Equal(rom[0x6FF], bus.Read(0xCEFF));
        Assert.Equal(rom[0x700], bus.Read(0xCF00));
        Assert.Equal(rom[0x7FF], bus.Read(0xCFFF));
        Assert.Equal(-1, bus.SelectedSlot);
        Assert.Equal(0xFF, bus.Read(0xC800));
    }

    [Fact]
    public void CfffReleasesOwnerAndAnotherCardCanTakeSharedRomWindow()
    {
        Apple2ExpansionBus bus = new();
        Apple2SuperSerialCard serial = new(new SerialHostEndpoint(), new byte[Apple2SuperSerialCard.RomLength]);
        Apple2Disk2Card disk = new(new byte[256], new byte[256]);
        bus.Insert(2, serial);
        bus.Insert(6, disk);

        _ = bus.Read(0xC200);
        Assert.Equal(0, bus.Read(0xC800));
        _ = bus.Read(0xC600);
        Assert.Equal(6, bus.SelectedSlot);
        Assert.Equal(0xFF, bus.Read(0xC800));
        _ = bus.Read(0xC200);
        Assert.Equal(2, bus.SelectedSlot);
        _ = bus.Read(0xCFFF);
        Assert.Equal(-1, bus.SelectedSlot);
    }

    [Fact]
    public void InsertingAnotherCardInSlotTwoIsRejected()
    {
        Apple2ExpansionBus bus = new();
        bus.Insert(2, new Apple2SuperSerialCard(new SerialHostEndpoint()));

        Assert.Throws<InvalidOperationException>(() => bus.Insert(2, new Apple2SuperSerialCard(new SerialHostEndpoint())));
    }

    [Fact]
    public void SerialCardIrqReachesCpuLineAndStatusReadClearsIt()
    {
        Apple2ExpansionBus bus = new();
        Apple2SuperSerialCard card = new(new SerialHostEndpoint());
        bus.Insert(2, card);
        byte[] rom = new byte[Apple2Bus.RomLength];
        Array.Fill(rom, (byte)0xEA);
        rom[0x1FFC] = 0x00;
        rom[0x1FFD] = 0x02;
        rom[0x1FFE] = 0x00;
        rom[0x1FFF] = 0xE1;
        Apple2Machine machine = Apple2Machine.Create(rom, bus);
        byte[] ram = new byte[Apple2Bus.RamLength];
        byte[] program = [0xA9, 0x1E, 0x8D, 0xAB, 0xC0, 0xA9, 0x09, 0x8D, 0xAA, 0xC0, 0x58, 0x4C, 0x0B, 0x02];
        program.CopyTo(ram, 0x0200);
        machine.Bus.RestoreRam(ram);
        Assert.True(card.Acia.TrySendToComputer(0x41));

        Cpu6502 cpu = (Cpu6502)machine.Machine.Cpu;
        for (int instruction = 0; instruction < 3_000 && cpu.ProgramCounter != 0xE100; instruction++)
            _ = machine.Machine.RunInstruction();

        Assert.True(card.Acia.Irq);
        Assert.Equal((uint)0xE100, cpu.ProgramCounter);
        Assert.NotEqual(0, card.ReadIo(9) & 0x80);
        Assert.False(card.Acia.Irq);
    }

    [Fact]
    public void SlotTwoRegistersExpose6551BaudAndReceiveData()
    {
        Apple2SuperSerialCard card = new(new SerialHostEndpoint());

        Assert.Equal(0x00, card.ReadIo(0x0A));
        card.WriteIo(0x0B, 0x1E);
        Assert.Equal(9_600, card.Acia.ChipSettings?.Baud);
        card.WriteIo(0x0A, 0x0B);
        card.Acia.WirePlug = true;
        card.WriteIo(0x08, 0x5A);
        card.Advance(Apple2Machine.ClockHz / 10);
        card.Advance(Apple2Machine.ClockHz / 10);
        card.Advance(Apple2Machine.ClockHz / 10);

        Assert.Equal(0x5A, card.ReadIo(0x08));
    }

    [Fact]
    public void DipBanksAndAciaRegistersFollowAddressLines()
    {
        Apple2SuperSerialCard card = new(new SerialHostEndpoint());
        Assert.Equal(0xEC, card.ReadIo(1));
        Assert.Equal(0x53, card.ReadIo(2));
        Assert.Equal(0x40, card.ReadIo(0));
        Assert.Equal(0xFF, card.ReadIo(3));
        card.WriteIo(0x0F, 0x1E);
        Assert.Equal(0x1E, card.ReadIo(0x0B));
        card.Reset();
        Assert.Equal(0, card.ReadIo(0x0A));
        Assert.Equal(0, card.ReadIo(0x0B));
    }

    [Fact]
    public void SlotTwoControlAndCommandConfigureFraming()
    {
        Apple2SuperSerialCard card = new(new SerialHostEndpoint());
        card.WriteIo(0x0B, 0xB8); // 1200 baud, 7 data bits, two stop bits
        card.WriteIo(0x0A, 0x6B); // even parity

        Assert.Equal(new SerialLineSettings(1200, 7, SerialParity.Even, 2), card.Acia.ChipSettings);
        card.Reset();
        Assert.Null(card.Acia.ChipSettings);
        Assert.Equal(0, card.ReadIo(0x0A));
        Assert.Equal(0, card.ReadIo(0x0B));
    }

    [Fact]
    public void RejectsWrongFirmwareSizeAndSupportsCardWithoutRom()
    {
        Assert.Throws<ArgumentException>(() => new Apple2SuperSerialCard(new SerialHostEndpoint(), new byte[256]));
        Apple2SuperSerialCard card = new(new SerialHostEndpoint());
        Assert.False(card.HasSlotRom);
        Assert.False(card.HasExpansionRom);
        Assert.Equal(0xFF, card.ReadRom(0));
    }
}
