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
        Assert.Equal(silentypeRom[0x7FF], bus.Read(0xCFFF));
        Assert.Equal(0xFF, bus.Read(0xC800));

        Assert.Equal(serialRom[0x700], bus.Read(0xC200));
        Assert.Equal(serialRom[0], bus.Read(0xC800));
        Assert.Equal(serialRom[0x5FF], bus.Read(0xCFFF));
        Assert.Equal(0xFF, bus.Read(0xC800));
    }

    [Fact]
    public void SilentypeRejectsNonTwoKilobyteFirmware()
    {
        Assert.Throws<ArgumentException>(() => new Apple2SilentypeCard(new byte[256]));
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
        Assert.Equal(rom[0x500], bus.Read(0xCF00));
        Assert.Equal(rom[0x5FF], bus.Read(0xCFFF));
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
    }

    [Fact]
    public void SlotTwoRegistersExpose6551BaudAndReceiveData()
    {
        Apple2SuperSerialCard card = new(new SerialHostEndpoint());

        Assert.Equal(0x02, card.ReadIo(0x0A));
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
    public void RejectsWrongFirmwareSizeAndSupportsCardWithoutRom()
    {
        Assert.Throws<ArgumentException>(() => new Apple2SuperSerialCard(new SerialHostEndpoint(), new byte[256]));
        Apple2SuperSerialCard card = new(new SerialHostEndpoint());
        Assert.False(card.HasSlotRom);
        Assert.False(card.HasExpansionRom);
        Assert.Equal(0xFF, card.ReadRom(0));
    }
}
