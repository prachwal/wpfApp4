namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2ExpansionCardsTests
{
    [Fact]
    public void MemoryExpansionCardSupports1MiBAutoIncrementAndOutOfRangeDetection()
    {
        Apple2ExpansionBus slots = new();
        Apple2MemoryExpansionCard card = new();
        slots.Insert(Apple2MemoryExpansionCard.Slot, card);

        slots.Write(0xC0C0, 0xFE);
        slots.Write(0xC0C1, 0xFF);
        slots.Write(0xC0C2, 0x0F); // 0x0FFFFE (last 2 bytes of 1 MiB)
        slots.Write(0xC0C3, 0x42);
        slots.Write(0xC0C3, 0x99);
        slots.Write(0xC0C3, 0x77); // 0x100000 -> out of 1 MiB range

        slots.Write(0xC0C0, 0xFE);
        slots.Write(0xC0C1, 0xFF);
        slots.Write(0xC0C2, 0x0F);
        Assert.Equal(0x42, slots.Read(0xC0C3));
        Assert.Equal(0x99, slots.Read(0xC0C3));
        Assert.Equal(0xFF, slots.Read(0xC0C3));
    }

    [Fact]
    public void ClockCardLatchesHostTimeInThunderclockBcdNibbles()
    {
        DateTime fixedTime = new(2026, 12, 17, 8, 5, 9);
        Apple2ClockCard card = new(timeSource: () => fixedTime);
        Apple2ExpansionBus slots = new();
        slots.Insert(Apple2ClockCard.Slot, card);

        // Strobe high latches fixedTime and resets bit index to 0.
        slots.Write(0xC0D0, 0x04);
        slots.Write(0xC0D0, 0x00);

        // First nibble = Month % 10 = 2 (0b0010 -> bits: 0, 1, 0, 0)
        int monthOnes = 0;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((slots.Read(0xC0D0) & 0x80) != 0) monthOnes |= 1 << bit;
            slots.Write(0xC0D0, 0x02);
            slots.Write(0xC0D0, 0x00);
        }
        Assert.Equal(2, monthOnes);
    }

    [Fact]
    public void EightyColumnCardMapsCrtcBanksAndActivatesOnSlotThreeRead()
    {
        byte[] rom = new byte[Apple2EightyColumnCard.RomLength];
        rom[0x700] = 0x2C;
        rom[0x10] = 0xA9;
        Apple2ExpansionBus slots = new();
        Apple2EightyColumnCard card = new(rom);
        slots.Insert(Apple2EightyColumnCard.Slot, card);

        Assert.False(card.IsDisplayActive);
        Assert.Equal(0x2C, slots.Read(0xC300));
        Assert.True(card.IsDisplayActive);
        Assert.Equal(0xA9, slots.Read(0xC810));

        // Select VRAM bank 2 via $C0B8 (offset 8 -> (8 >> 2) & 3 = 2)
        slots.Write(0xC0B8, 0x00);
        Assert.Equal(2, card.Bank);
        slots.Write(0xCC05, 0xC1);
        Assert.Equal(0xC1, slots.Read(0xCC05));
        Assert.Equal(0xC1, card.ReadVram(2 * 512 + 5));
    }

    [Fact]
    public void Z80SoftCardTranslatesAddressesAndRunsCpmStyleRoutineBackTo6502()
    {
        byte[] rom = new byte[Apple2Machine.RomLength];
        // 6502 at $E000: STA $C0D0 (switch to Z80), then NOP loop
        rom[0x000] = 0x8D;
        rom[0x001] = 0xD0;
        rom[0x002] = 0xC0;
        rom[0x003] = 0xEA;
        rom[0x004] = 0x4C;
        rom[0x005] = 0x03;
        rom[0x006] = 0xE0;
        rom[0x1FFC] = 0x00;
        rom[0x1FFD] = 0xE0;

        Apple2ExpansionBus slots = new();
        Apple2Machine machine = Apple2Machine.Create(rom, slots);
        Apple2Z80Card z80 = new(machine.Bus);
        slots.Insert(Apple2Z80Card.Slot, z80);

        // Z80 program at Z80 $0000 (= Apple II $1000):
        //   LD HL, $0010     ; 21 10 00 (message at Z80 $0010 = Apple II $1010)
        //   LD DE, $F400     ; 11 00 F4 (Apple II Text Page 1 $0400)
        //   LD BC, 7         ; 01 07 00 ("CP/M OK")
        //   LDIR             ; ED B0
        //   LD ($E0D0), A    ; 32 D0 E0 (switch back to 6502 via $C0D0)
        //   HALT             ; 76
        byte[] z80Code =
        [
            0x21, 0x10, 0x00,
            0x11, 0x00, 0xF4,
            0x01, 0x07, 0x00,
            0xED, 0xB0,
            0x32, 0xD0, 0xE0,
            0x76
        ];
        for (int i = 0; i < z80Code.Length; i++) machine.Bus.Write((uint)(0x1000 + i), z80Code[i]);
        byte[] msg = "CP/M OK"u8.ToArray();
        for (int i = 0; i < msg.Length; i++) machine.Bus.Write((uint)(0x1010 + i), (byte)(msg[i] | 0x80));

        // 6502 executes STA $C0D0 -> activates Z80
        machine.Machine.Cpu.Step();
        Assert.True(z80.IsZ80Active);

        // Run Z80 until it switches back to 6502
        for (int i = 0; i < 64 && z80.IsZ80Active; i++) z80.Step();
        Assert.False(z80.IsZ80Active);

        for (int i = 0; i < msg.Length; i++)
            Assert.Equal((byte)(msg[i] | 0x80), machine.Bus.Peek((ushort)(0x0400 + i)));
    }

    [Fact]
    public void ProDosHardDiskCardExposesSignatureAndReadsWritesBlocks()
    {
        Apple2ExpansionBus slots = new();
        Apple2Bus bus = new(new byte[Apple2Machine.RomLength], slots);
        Apple2ProDosHardDiskCard hdd = new(bus);
        slots.Insert(Apple2ProDosHardDiskCard.Slot, hdd);

        Assert.Equal(0x20, slots.Read(0xC701));
        Assert.Equal(0x00, slots.Read(0xC703));
        Assert.Equal(0x03, slots.Read(0xC705));
        Assert.Equal(0x00, slots.Read(0xC707));

        byte[] image = new byte[4 * Apple2ProDosHardDiskCard.BlockSize];
        image[Apple2ProDosHardDiskCard.BlockSize + 10] = 0x5A;
        hdd.LoadImage(image, writeProtected: false);

        // Read block 1 into $2000
        bus.Write(0x0042, 1);
        bus.Write(0x0044, 0x00);
        bus.Write(0x0045, 0x20);
        bus.Write(0x0046, 0x01);
        bus.Write(0x0047, 0x00);
        slots.Write(0xC0F0, 0);
        Assert.Equal(0x00, slots.Read(0xC0F1));
        Assert.Equal(0x5A, bus.Peek(0x200A));

        // Write $3000 back to block 2
        bus.Write(0x3005, 0xC3);
        bus.Write(0x0042, 2);
        bus.Write(0x0044, 0x00);
        bus.Write(0x0045, 0x30);
        bus.Write(0x0046, 0x02);
        bus.Write(0x0047, 0x00);
        slots.Write(0xC0F0, 0);
        Assert.Equal(0x00, slots.Read(0xC0F1));
        Assert.True(hdd.HasUnsavedChanges);
        Assert.Equal(0xC3, hdd.CopyImage()![2 * Apple2ProDosHardDiskCard.BlockSize + 5]);
    }

    [Fact]
    public void Saturn128kCardSwitchesEightIndependentBanks()
    {
        Apple2ExpansionBus slots = new();
        Apple2Saturn128kCard saturn = new();
        slots.Insert(Apple2Saturn128kCard.Slot, saturn);
        Apple2Bus bus = new(new byte[Apple2Bus.RomLength], slots);

        // Enable write + read on bank 0 (two reads of $C083)
        _ = bus.Read(0xC083);
        _ = bus.Read(0xC083);
        bus.Write(0xD000, 0x11);

        // Switch to bank 5 ($C08D: A3=1, A2=1, A1=0, A0=1 -> bank 5)
        _ = bus.Read(0xC08D);
        Assert.Equal(5, saturn.SelectedBank);
        bus.Write(0xD000, 0x55);

        // Switch back to bank 0 ($C084)
        _ = bus.Read(0xC084);
        Assert.Equal(0, saturn.SelectedBank);
        Assert.Equal(0x11, bus.Read(0xD000));

        // Back to bank 5 ($C08D)
        _ = bus.Read(0xC08D);
        Assert.Equal(0x55, bus.Read(0xD000));
    }

    [Fact]
    public void MockingboardCardProgramsPsgVia6522AndProducesAudioAndIrq()
    {
        Apple2ExpansionBus slots = new();
        Apple2MockingboardCard mockingboard = new();
        slots.Insert(Apple2MockingboardCard.Slot, mockingboard);

        // Configure VIA1 Port A & Port B as outputs
        slots.Write(0xC403, 0xFF); // DDRA
        slots.Write(0xC402, 0x07); // DDRB (bits 0..2)

        // Reset AY1 (PB2=0) then release reset (PB2=1)
        slots.Write(0xC400, 0x00);
        slots.Write(0xC400, 0x04);

        // Latch register 8 (Channel A volume)
        slots.Write(0xC401, 0x08);
        slots.Write(0xC400, 0x07); // BDIR=1, BC1=1, /RST=1
        slots.Write(0xC400, 0x04); // inactive

        // Write value 15 to register 8
        slots.Write(0xC401, 0x0F);
        slots.Write(0xC400, 0x06); // BDIR=1, BC1=0, /RST=1
        slots.Write(0xC400, 0x04); // inactive

        Assert.Equal(0x0F, mockingboard.Ay1.ReadRegister(8));

        // Enable Timer 1 IRQ on VIA1
        slots.Write(0xC40E, 0xC0); // IER: Set T1
        slots.Write(0xC404, 0x04); // T1L-L
        slots.Write(0xC405, 0x00); // T1C-H -> starts timer
        slots.Advance(20);
        Assert.True(mockingboard.InterruptPending);
        Assert.True(slots.InterruptPending);
    }

    [Fact]
    public void GrapplerPlusCardMapsSlotAndExpansionRomAndPrintsBytes()
    {
        byte[] rom = new byte[Apple2GrapplerPlusCard.RomLength4K];
        rom[0x0005] = 0x38;
        rom[0x0810] = 0xAB;
        List<byte> printed = [];
        Apple2ExpansionBus slots = new();
        slots.Insert(Apple2GrapplerPlusCard.Slot, new Apple2GrapplerPlusCard(printed.Add, rom));

        Assert.Equal(0x38, slots.Read(0xC105));
        Assert.Equal(0xAB, slots.Read(0xC810));
        slots.Write(0xC090, (byte)'G');
        Assert.Single(printed);
        Assert.Equal((byte)'G', printed[0]);
    }

    [Fact]
    public void MouseCardTracksClampedPositionButtonAndVblIrq()
    {
        Apple2ExpansionBus slots = new();
        Apple2MouseCard mouse = new();
        slots.Insert(Apple2MouseCard.Slot, mouse);

        mouse.SetClamp(0, 320, 0, 200);
        mouse.SetPosition(500, 120, buttonDown: true);
        Assert.Equal(320, mouse.X);
        Assert.Equal(120, mouse.Y);
        Assert.True(mouse.ButtonDown);

        // Enable mouse + VBL IRQ (mode 0x09)
        slots.Write(0xC0A5, 0x09);
        slots.Advance(Apple2Machine.ClockHz / 30);
        Assert.True(mouse.InterruptPending);
        Assert.True(slots.InterruptPending);

        // Serve/acknowledge IRQ via offset 6
        _ = slots.Read(0xC0A6);
        Assert.False(mouse.InterruptPending);
    }

    [Fact]
    public void Uthernet2CardEnforcesNetworkConsentGateAndIndirectRegisters()
    {
        WpfApp4.Emu.Devices.Network.NetworkConsent consent = new();
        WpfApp4.Emu.Devices.Network.HostNetworkGate gate = new(new(), consent);
        Apple2ExpansionBus slots = new();
        slots.Insert(Apple2Uthernet2Card.Slot, new Apple2Uthernet2Card(gate));

        // Write IP/mode via indirect addressing ($C0B5=AR0, $C0B6=AR1, $C0B7=DR)
        slots.Write(0xC0B5, 0x04);
        slots.Write(0xC0B6, 0x01); // S0_CR = 0x0401
        slots.Write(0xC0B7, 0x01); // OPEN command — blocked while consent is off
        slots.Write(0xC0B5, 0x04);
        slots.Write(0xC0B6, 0x01);
        Assert.Equal(0x00, slots.Read(0xC0B7));

        // Grant consent -> S0_CR write succeeds
        consent.Set(true);
        slots.Write(0xC0B5, 0x04);
        slots.Write(0xC0B6, 0x01);
        slots.Write(0xC0B7, 0x01);
        slots.Write(0xC0B5, 0x04);
        slots.Write(0xC0B6, 0x01);
        Assert.Equal(0x01, slots.Read(0xC0B7));
    }

    [Fact]
    public void JoyportCardExposesTwoDigitalAndAnalogJoystickPorts()
    {
        Apple2ExpansionBus slots = new();
        Apple2JoyportCard joyport = new();
        slots.Insert(Apple2JoyportCard.Slot, joyport);

        Assert.Equal(0xFF, slots.Read(0xC0C0));
        Assert.Equal(0xFF, slots.Read(0xC0C1));
        Assert.Equal(128, slots.Read(0xC0C4));

        joyport.SetPort(1, up: true, down: false, left: true, right: false, fire: true);
        joyport.SetPort(2, up: false, down: true, left: false, right: true, fire: false);

        Assert.Equal(0xEA, slots.Read(0xC0C0)); // bits 0 (up), 2 (left), 4 (fire) cleared
        Assert.Equal(0xF5, slots.Read(0xC0C1)); // bits 1 (down), 3 (right) cleared
        Assert.Equal(0, slots.Read(0xC0C4));    // Port 1 X = left (0)
        Assert.Equal(0, slots.Read(0xC0C5));    // Port 1 Y = up (0)
        Assert.Equal(255, slots.Read(0xC0C6));  // Port 2 X = right (255)
        Assert.Equal(255, slots.Read(0xC0C7));  // Port 2 Y = down (255)
    }
}
