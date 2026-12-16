namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2BusTests
{
    [Fact]
    public void BusMapsRamAndRomAndKeepsPeekSideEffectFree()
    {
        byte[] rom = new byte[Apple2MachineRomLength];
        rom[0] = 0xA9;
        Apple2Bus bus = new(rom);
        bus.Write(0xBFFF, 0x42);
        bus.SendKey((byte)'A');

        Assert.Equal(0x42, bus.Read(0xBFFF));
        Assert.Equal(0xC1, bus.Peek(0xC000));
        Assert.True(bus.KeyboardStrobe);
        Assert.Equal(0xA9, bus.Peek(0xE000));
        Assert.Equal((byte)'A', bus.Read(0xC010));
        Assert.False(bus.KeyboardStrobe);
    }

    [Fact]
    public void ExpansionBusSelectsCardAndReleasesSharedWindowAtCfff()
    {
        Apple2ExpansionBus bus = new();
        bus.Insert(2, new TestCard(0x22, 0x82));
        bus.Insert(5, new TestCard(0x55, 0x85));

        Assert.Equal(0x22, bus.Read(0xC200));
        Assert.Equal(2, bus.SelectedSlot);
        Assert.Equal(0x82, bus.Read(0xC800));
        Assert.Equal(0x82, bus.Read(0xCFFF));
        Assert.Equal(-1, bus.SelectedSlot);
        Assert.Equal(0xFF, bus.Read(0xC800));
        Assert.Equal(0x55, bus.Read(0xC500));
        Assert.Equal(0x85, bus.Read(0xC801));
    }

    [Fact]
    public void LanguageCardRequiresPrewriteAndSwitchesBanks()
    {
        Apple2ExpansionBus slots = new();
        Apple2LanguageCard card = new();
        slots.Insert(0, card);
        Apple2Bus bus = new(new byte[Apple2MachineRomLength], slots);

        bus.Read(0xC083);
        Assert.Equal(0, bus.Peek(0xD000));
        bus.Write(0xD000, 0x12);
        Assert.Equal(0, bus.Peek(0xD000));
        bus.Read(0xC083);
        bus.Write(0xD000, 0x12);
        Assert.Equal(0x12, bus.Peek(0xD000));

        bus.Read(0xC08B);
        bus.Read(0xC08B);
        bus.Write(0xD000, 0x34);
        Assert.Equal(0x34, bus.Peek(0xD000));
        bus.Read(0xC083);
        Assert.Equal(0x12, bus.Peek(0xD000));
    }

    [Fact]
    public void LanguageCardSoftSwitchesSelectRamOrRomCorrectly()
    {
        byte[] rom = new byte[Apple2MachineRomLength];
        rom[0] = 0xAA;
        Apple2ExpansionBus slots = new();
        slots.Insert(0, new Apple2LanguageCard());
        Apple2Bus bus = new(rom, slots);

        // Write 0x55 to LC bank 2 ($C083 x2)
        bus.Read(0xC083);
        bus.Read(0xC083);
        bus.Write(0xE000, 0x55);
        Assert.Equal(0x55, bus.Peek(0xE000));

        // $C080: Read RAM, Write Protect
        bus.Read(0xC080);
        Assert.Equal(0x55, bus.Peek(0xE000));
        bus.Write(0xE000, 0x77);
        Assert.Equal(0x55, bus.Peek(0xE000));

        // $C081: Read ROM, Write Enable (on 2nd read)
        bus.Read(0xC081);
        Assert.Equal(0xAA, bus.Peek(0xE000));
        bus.Read(0xC081);
        bus.Write(0xE000, 0x88);

        // $C082: Read ROM, Write Protect
        bus.Read(0xC082);
        Assert.Equal(0xAA, bus.Peek(0xE000));
        bus.Write(0xE000, 0x99);

        // $C080 confirms 0x88 was written under $C081 and 0x99 was blocked under $C082
        bus.Read(0xC080);
        Assert.Equal(0x88, bus.Peek(0xE000));
    }

    [Fact]
    public void ProgrammerAidMapsAtD000AndLanguageCardRamTakesPriority()
    {
        byte[] aid = new byte[Apple2Bus.ProgrammerAidRomLength];
        aid[0] = 0xA5;
        aid[^1] = 0x5A;
        Apple2ExpansionBus slots = new();
        Apple2Bus bus = new(new byte[Apple2MachineRomLength], slots, programmerAidRom: aid);

        Assert.Equal(0xA5, bus.Peek(0xD000));
        Assert.Equal(0x5A, bus.Peek(0xD7FF));
        Assert.Equal(0xFF, bus.Peek(0xD800));

        slots.Insert(0, new Apple2LanguageCard());
        bus.Read(0xC083);
        bus.Read(0xC083);
        Assert.Equal(0, bus.Peek(0xD000));
        bus.Write(0xD000, 0x31);
        Assert.Equal(0x31, bus.Peek(0xD000));
    }

    [Fact]
    public void ExtendedRomMapsAtD000ToDfffAndLanguageCardRamTakesPriority()
    {
        byte[] ext = new byte[Apple2Bus.ExtendedRomLength];
        ext[0] = 0x4C;
        ext[^1] = 0x60;
        Apple2ExpansionBus slots = new();
        Apple2Bus bus = new(new byte[Apple2MachineRomLength], slots, extendedRom: ext);

        Assert.Equal(0x4C, bus.Peek(0xD000));
        Assert.Equal(0x60, bus.Peek(0xDFFF));

        slots.Insert(0, new Apple2LanguageCard());
        bus.Read(0xC083);
        bus.Read(0xC083);
        Assert.Equal(0, bus.Peek(0xD000));
        bus.Write(0xDFFF, 0x99);
        Assert.Equal(0x99, bus.Peek(0xDFFF));
    }

    [Fact]
    public void ExpansionBusRejectsInvalidAndOccupiedSlots()
    {
        Apple2ExpansionBus bus = new();
        bus.Insert(1, new TestCard(1, 2));

        Assert.Throws<InvalidOperationException>(() => bus.Insert(1, new TestCard(1, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => bus.Insert(8, new TestCard(1, 2)));
    }

    [Fact]
    public void ExpansionWithoutRomDoesNotClaimSharedWindow()
    {
        Apple2ExpansionBus bus = new();
        bus.Insert(3, new TestCard(0x33, 0x83, false));

        Assert.Equal(0xFF, bus.Read(0xC300));
        Assert.Equal(-1, bus.SelectedSlot);
        Assert.Equal(0xFF, bus.Read(0xC800));
    }

    [Fact]
    public void MachineStartsAtRomResetVector()
    {
        byte[] rom = new byte[Apple2MachineRomLength];
        rom[0x1FFC] = 0x34;
        rom[0x1FFD] = 0xF2;
        Apple2Machine machine = Apple2Machine.Create(rom);

        Assert.Equal(0xF234u, machine.Machine.Cpu.ProgramCounter);
    }

    [Fact]
    public void GameIoReadsButtonsAndTimesPaddlesAfterTrigger()
    {
        Apple2Bus bus = new(new byte[Apple2MachineRomLength]);
        bus.SetPaddle(0, 2);
        bus.SetButton(0, true);
        Assert.Equal(0x80, bus.Read(0xC061));
        Assert.Equal(0x80, bus.Peek(0xC069));
        bus.Write(0xC070, 0);
        Assert.Equal(0x80, bus.Read(0xC064));
        bus.AdvanceCycles(22);
        Assert.Equal(0x00, bus.Read(0xC064));
    }

    [Fact]
    public void PaddleTimerUsesCpuCyclesAndLatchesPositionAtTrigger()
    {
        byte[] rom = new byte[Apple2MachineRomLength];
        Array.Fill(rom, (byte)0xEA);
        rom[0x1FFC] = 0x00;
        rom[0x1FFD] = 0xE0;
        Apple2Machine machine = Apple2Machine.Create(rom);
        machine.Bus.SetPaddle(0, 2);
        machine.Bus.Write(0xC070, 0);
        machine.Bus.SetPaddle(0, 255);

        for (int i = 0; i < 10; i++) machine.Machine.Cpu.Step();
        Assert.Equal(0x80, machine.Bus.Peek(0xC064));
        machine.Machine.Cpu.Step();
        Assert.Equal(0x00, machine.Bus.Peek(0xC064));
    }

    [Fact]
    public void AnnunciatorSoftSwitchesSetAndClearOutputs()
    {
        Apple2Bus bus = new(new byte[Apple2MachineRomLength]);
        bus.Write(0xC059, 0);
        Assert.True(bus.Annunciators[0]);
        bus.Read(0xC058);
        Assert.False(bus.Annunciators[0]);
    }

    private const int Apple2MachineRomLength = 8 * 1024;

    private sealed class TestCard(byte rom, byte expansionRom, bool hasExpansionRom = true) : IApple2ExpansionCard
    {
        public string Name => "Test card";
        public bool HasSlotRom => hasExpansionRom;
        public bool HasExpansionRom => hasExpansionRom;
        public byte ReadIo(uint offset) => (byte)(0x10 | offset);
        public void WriteIo(uint offset, byte value) { }
        public byte ReadRom(uint offset) => rom;
        public byte ReadExpansionRom(uint offset) => expansionRom;
        public void WriteExpansion(uint offset, byte value) { }
        public void Reset() { }
        public void Advance(long cycles) { }
    }
}
