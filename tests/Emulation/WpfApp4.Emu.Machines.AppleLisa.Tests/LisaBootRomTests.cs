using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.AppleLisa;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

/// <summary>
/// The local 16 KiB boot ROM (341-0175-H/341-0176-H interleaved) gates two bus windows nothing else exercises, so the
/// regression only shows up with the image present. Measured 2026-12-13 without the fixes: the ROM dies on the
/// keyboard access at $FE0352 (TST.B $FCE00A), the exception frame write to its stack at $000480 faults as well, and
/// the CPU shuts down after 345 352 cycles; the machine silently resets and the ROM starts over, which shows up as an
/// unchanging blank frame.
/// </summary>
public sealed class LisaBootRomTests(ITestOutputHelper output)
{
    [LocalLisaRomFact]
    public void BootRomPassesItsHardwareProbesAndKeepsExecuting()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        bool restarted = false;
        bool reachedRamSizing = false;
        int instructions = 0;
        for (; instructions < 200_000 && !cpu.Halted && !cpu.Shutdown; instructions++)
        {
            _ = machine.Machine.RunInstruction();
            uint pc = cpu.ProgramCounter;
            if (instructions > 0 && pc == 0x00FE_00F6) { restarted = true; break; }
            if (pc is >= 0x00FE_0440 and < 0x00FE_0500) reachedRamSizing = true;
        }

        output.WriteLine($"instructions={instructions} cycles={machine.Machine.TotalCpuCycles} PC=${cpu.ProgramCounter:X6} " +
                         $"A7=${cpu.GetRegister("SP"):X6} restarted={restarted} reachedRamSizing={reachedRamSizing}");
        Assert.False(restarted, "A shutdown would restart the ROM at the reset entry $FE00F6.");
        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
        Assert.NotEqual(0x00FE_0352u, cpu.ProgramCounter);
        Assert.True(reachedRamSizing, "The ROM has to get past $FCE00A into the MMU descriptor walk and the RAM sizing.");
    }

    /// <summary>
    /// The keyboard COPS path end to end: the ROM settles in its CA1 poll at $FE2DC0-$FE2DCE, a queued key byte is put
    /// on port A with a CA1 pulse, the ROM's ISR reads ORA, clears the CA1 flag and leaves the poll.
    /// </summary>
    [LocalLisaRomFact]
    public void InjectedKeyLeavesTheCa1Poll()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        int instructions = 0;
        while (instructions < 2_000_000 && !InPoll(cpu) && !cpu.Halted && !cpu.Shutdown) { _ = machine.Machine.RunInstruction(); instructions++; }

        Assert.True(InPoll(cpu), $"The ROM should wait in the CA1 poll, PC=${cpu.ProgramCounter:X6}.");
        Assert.Equal(0x82, machine.Bus.CopsVia.Read(14)); // IER: CA1 enabled by the command routine
        Assert.Equal(0x00, machine.Bus.CopsVia.PortADirection); // port A released to input
        Assert.True(machine.Bus.Cops.KeyboardAddressed, "The command transfer has to be acknowledged first.");

        Assert.True(machine.TryQueueKeyEvent(LisaKeyboard.Event(0, 1)));
        bool leftPoll = false;
        for (int i = 0; i < 20_000 && !leftPoll; i++)
        {
            _ = machine.Machine.RunInstruction();
            leftPoll = !InPoll(cpu);
        }
        // The event is two bytes: leaving the poll only means the reader took the $80 prefix; it then reads the code.
        _ = machine.Machine.Run(200_000, CancellationToken.None);

        output.WriteLine($"instructions={instructions} PC=${cpu.ProgramCounter:X6} leftPoll={leftPoll} queued={machine.Bus.Cops.QueuedKeys} " +
                         $"$1B2=${machine.Bus.Ram[0x1B2]:X2}");
        Assert.True(leftPoll, "The ISR has to consume the key and leave the CA1 poll.");
        Assert.Equal(0, machine.Bus.Cops.QueuedKeys);
        Assert.Equal(0x00, machine.Bus.CopsVia.Read(13) & 0x02); // the ORA read cleared the CA1 flag
        // The reader at $FE2D40-$FE2D7C takes the $80 prefix, then stores the event code at $01B2; a bare code never gets there.
        Assert.Equal(LisaKeyboard.Event(0, 1), machine.Bus.Ram[0x1B2]);
        Assert.True(machine.TryQueueKey(LisaKeyboard.Event(0, 2)));
        _ = machine.Machine.Run(50_000, CancellationToken.None);
        Assert.Equal(LisaKeyboard.Event(0, 1), machine.Bus.Ram[0x1B2]); // an unframed byte is dropped by the dispatcher
        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
    }

    /// <summary>
    /// The pointing device end to end: the ROM keeps the cursor at $486/$488 (startup panel: 360,182), a pointer packet
    /// moves it with the ROM's own acceleration, and while it sits over one of the panel regions the ROM's hit test
    /// ($FE2E46) draws that region - a visible change of the frame.
    /// </summary>
    [LocalLisaRomFact]
    public void PointerPacketMovesTheCursorAndHighlightsThePanelRegion()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        for (int i = 0; i < 3_000_000 && !InPoll(cpu); i++) _ = machine.Machine.RunInstruction();
        Assert.True(InPoll(cpu));
        Assert.True(machine.TryReadPointerPosition(out int x, out int y, out int threshold));
        output.WriteLine($"boot cursor=({x},{y}) threshold={threshold} mouseReported={machine.Bus.Cops.MouseReported}");
        Assert.Equal((360, 182), (x, y));
        Assert.Equal(8, threshold);
        Assert.False(machine.Bus.Cops.MouseReported);

        int before = DarkPixels(machine);
        Assert.True(machine.TryQueueMouse(40, 0));
        _ = machine.Machine.Run(400_000, CancellationToken.None);
        Assert.True(machine.TryReadPointerPosition(out int movedX, out int movedY, out _));
        int afterMove = DarkPixels(machine);
        output.WriteLine($"after (+40,0): cursor=({movedX},{movedY}) dark {before} -> {afterMove} reported={machine.Bus.Cops.MouseReported}");
        Assert.Equal((420, 182), (movedX, movedY));            // 40 counts is 60 pixels horizontally
        Assert.True(machine.Bus.Cops.MouseReported);            // the first packet announces the mouse
        Assert.True(afterMove > before + 1000, "the region under the pointer has to be drawn"); // 78 101 -> 80 013

        Assert.True(machine.TryQueueMouse(0, 40));
        _ = machine.Machine.Run(400_000, CancellationToken.None);
        Assert.True(machine.TryReadPointerPosition(out int leftX, out int leftY, out _));
        int afterLeave = DarkPixels(machine);
        output.WriteLine($"after (0,+40): cursor=({leftX},{leftY}) dark {afterMove} -> {afterLeave}");
        Assert.Equal((420, 222), (leftX, leftY));               // leaving the region clears the highlight again
        Assert.True(afterLeave < afterMove);

        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
    }

    /// <summary>
    /// The click, as measured on the ROM: while the pointer stands on a panel region the ROM waits in its hit loop
    /// ($FE2D0C), where $06 is the button event - the loop runs the hit test one last time and returns the region's own id
    /// ($F1 for "STARTUP FROM ...") to its panel loop at $FE262A, which then takes that action: the CPU leaves the loop and
    /// the frame goes from the highlighted panel (80 013) to the next stage (over 100 000 non-white pixels). Outside a
    /// region the same byte only clears $02A2 bit 4 and nothing happens. The start path then waits for hardware this
    /// machine does not have yet (it settles in the device-wait helper at $FE2138, which times out after 18M iterations).
    /// </summary>
    [LocalLisaRomFact]
    public void ClickOnTheStartupFromRegionLeavesTheHitLoop()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        for (int i = 0; i < 3_000_000 && !InPoll(cpu); i++) _ = machine.Machine.RunInstruction();
        Assert.True(InPoll(cpu));

        Assert.True(machine.TryQueueMouse(40, 0)); // hover "STARTUP FROM ..." at (420,182)
        _ = machine.Machine.Run(400_000, CancellationToken.None);
        int hovered = DarkPixels(machine);
        Assert.Equal((420, 182), ReadCursor(machine));
        Assert.Equal(0x70, machine.Bus.Ram[0x2A2]); // bit 4: the hit test is armed

        Assert.True(machine.TryQueueButton(true));
        _ = machine.Machine.Run(3_000_000, CancellationToken.None);
        int afterClick = DarkPixels(machine);
        output.WriteLine($"click: PC=${cpu.ProgramCounter:X6} 02A2=${machine.Bus.Ram[0x2A2]:X2} dark {hovered} -> {afterClick}");
        Assert.NotEqual(hovered, afterClick); // the highlighted panel is replaced by the next stage's screen
        Assert.True(Math.Abs(afterClick - hovered) > 2_000, "the ROM has to move on from the highlighted panel");
        Assert.False(InHitLoop(cpu) || InPoll(cpu), "the CPU has to leave the hit loop");
        Assert.Equal(0x00, machine.Bus.Ram[0x2A2]); // the panel state was torn down
        Assert.True(machine.TryQueueButton(false)); // the release only arms the pointer again
        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
    }

    /// <summary>
    /// The same button outside every region: the ROM's dispatcher clears $02A2 bit 4 and keeps waiting, so the panel is
    /// untouched (the release brings the arming bit back).
    /// </summary>
    [LocalLisaRomFact]
    public void ClickOutsideEveryRegionChangesNothing()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        for (int i = 0; i < 3_000_000 && !InPoll(cpu); i++) _ = machine.Machine.RunInstruction();
        Assert.True(InPoll(cpu));
        int before = DarkPixels(machine);

        Assert.True(machine.TryQueueButton(true)); // the pointer is at (360,182), left of every region
        _ = machine.Machine.Run(400_000, CancellationToken.None);
        Assert.Equal(before, DarkPixels(machine));
        Assert.Equal(0x60, machine.Bus.Ram[0x2A2]); // nothing to clear: the pointer was never armed
        Assert.True(InPoll(cpu));

        Assert.True(machine.TryQueueButton(false));
        _ = machine.Machine.Run(400_000, CancellationToken.None);
        Assert.Equal(0x70, machine.Bus.Ram[0x2A2]); // the release armed the pointer
        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
    }

    /// <summary>
    /// The identification the ROM runs right after it releases the keyboard reset: $FE09C2-$FE0A36 reads the device pair
    /// $87/$07 and then $80 with a code up to $DF. The code lands at $01B2 and increments the routine's keyboard counter;
    /// its exit code turns that counter into bit 23 of D7 ("no identity arrived", $FE0A4E) and the device counter into bit
    /// 24 ("more than one device", $FE0A5A). Measured with the announcement: $01B2=$2F and $0180=$01000004; with it dropped
    /// at the release: $01B2=$00 and $0180=$00800004. Bit 2 of that word comes from other boot code either way.
    /// </summary>
    [LocalLisaRomFact]
    public void TheKeyboardIdentifiesItselfAndTheRomAcceptsIt()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        for (int i = 0; i < 3_000_000 && !InPoll(cpu); i++) _ = machine.Machine.RunInstruction();
        Assert.True(InPoll(cpu), $"PC=${cpu.ProgramCounter:X6}");

        uint flags = ReadLong(machine, 0x180);
        output.WriteLine($"identification: PC=${cpu.ProgramCounter:X6} $1B2=${machine.Bus.Ram[0x1B2]:X2} $180=${flags:X8}");
        Assert.Equal(LisaCops.KeyboardId, machine.Bus.Ram[0x1B2]);
        Assert.Equal(0u, flags & 0x0080_0000);   // bit 23: the loop gave up waiting for a keyboard
        Assert.Equal(0x0100_0000u, flags & 0x0100_0000); // bit 24: a keyboard answered
        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
    }

    /// <summary>
    /// The clock: nothing asks for it during the boot, so the test enters the ROM's reader at $FE12A0 by hand, from a stack
    /// that returns to the poll. The routine sends command $02, reads $80, a marker byte of high nibble $E and five packed
    /// BCD values at $FE12AE-$FE12E0, stores them at $1B9-$1BF and returns with carry clear. The ROM writes the last four
    /// straight into the clock chip ($FCC1A1-$FCC1A4, $FE24D8-$FE24E2), so those are hour, minute, second and tenths; the
    /// first one is the day, which the ROM drops. Byte order is the documented one - the chip is not modelled.
    /// </summary>
    [LocalLisaRomFact]
    public void TheClockReaderTakesTheHostTimeFromTheKeyboardChip()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        for (int i = 0; i < 3_000_000 && !InPoll(cpu); i++) _ = machine.Machine.RunInstruction();
        Assert.True(InPoll(cpu), $"PC=${cpu.ProgramCounter:X6}");
        Assert.Equal(0, machine.Bus.Cops.ClockRequests); // the boot ROM never asks for the time

        WriteLong(machine, 0x7FF00, 0x00FE_2DBE); // the poll routine as the return address
        cpu.SetRegister("A7", 0x7FF00);
        DateTime before = DateTime.Now;
        cpu.SetRegister("PC", 0x00FE_12A0);
        for (int i = 0; i < 200_000 && (cpu.ProgramCounter < 0x00FE_2DBE || cpu.ProgramCounter > 0x00FE_2DD6); i++)
            _ = machine.Machine.RunInstruction();
        DateTime after = DateTime.Now;

        byte[] block = new byte[7];
        Array.Copy(machine.Bus.Ram, 0x1B9, block, 0, block.Length);
        output.WriteLine($"clock: PC=${cpu.ProgramCounter:X6} requests={machine.Bus.Cops.ClockRequests} " +
                         $"block={Convert.ToHexString(block)} SR=${cpu.GetRegister("SR"):X4}");
        Assert.Equal(1, machine.Bus.Cops.ClockRequests);
        Assert.Equal(LisaCops.KeyEventPrefix, block[0]);
        Assert.Equal(LisaCops.ClockMarker, block[1]);
        int day = FromPackedBcd(block[2]);
        int hour = FromPackedBcd(block[3]);
        int minute = FromPackedBcd(block[4]);
        int second = FromPackedBcd(block[5]);
        int tenths = FromPackedBcd(block[6]);
        Assert.InRange(day, 1, 31);
        Assert.InRange(hour, 0, 23);
        Assert.InRange(minute, 0, 59);
        Assert.InRange(second, 0, 59);
        Assert.InRange(tenths, 0, 9);
        Assert.True((hour == before.Hour && minute == before.Minute) || (hour == after.Hour && minute == after.Minute),
            $"the answer has to be the host clock, not a constant: {hour:X2}:{minute:X2} against {before:HH:mm}..{after:HH:mm}");
        Assert.Equal(0u, (uint)cpu.GetRegister("SR") & 0x0001); // carry clear: the routine got every byte in time
        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
    }

    /// <summary>
    /// A programmatic power-off is the keyboard event $80 + $FB. The ROM's reader at $FE2D72 hands it to $FE2DD8, which writes
    /// the system-control registers $FCC001/$FCC005; this machine decodes neither, so the ROM spins in the wait loop at
    /// $FE1E0x-$FE1E5x and nothing visible happens - no shutdown, no frame change. That is the modelled behaviour: the framing
    /// reaches the ROM, the effect does not exist yet.
    /// </summary>
    [LocalLisaRomFact]
    public void ThePowerOffEventReachesTheRomSystemControlPath()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        for (int i = 0; i < 3_000_000 && !InPoll(cpu); i++) _ = machine.Machine.RunInstruction();
        Assert.True(InPoll(cpu), $"PC=${cpu.ProgramCounter:X6}");
        int before = DarkPixels(machine);

        Assert.True(machine.TryQueuePowerOff());
        _ = machine.Machine.Run(200_000, CancellationToken.None);
        bool leftTheWaitLoop = cpu.ProgramCounter is < 0x00FE_1E00u or >= 0x00FE_1E60u;
        for (int i = 0; i < 2_000_000 && !InPoll(cpu); i++) _ = machine.Machine.RunInstruction();
        int after = DarkPixels(machine);
        output.WriteLine($"power off: leftWaitLoop={leftTheWaitLoop} PC=${cpu.ProgramCounter:X6} dark {before} -> {after} halted={cpu.Halted}");

        Assert.True(leftTheWaitLoop, "the controller answers the GOBYTE part of the system-control write");
        Assert.True(InPoll(cpu), $"the ROM has to come back to its key poll, PC=${cpu.ProgramCounter:X6}");
        // Nothing but the cursor blink moves: measured 6 pixels, the background the ROM restores under the pointer.
        Assert.InRange(after, before - 500, before + 500);
        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
    }

    private static (int X, int Y) ReadCursor(AppleLisaMachine machine)
    {
        Assert.True(machine.TryReadPointerPosition(out int x, out int y, out _));
        return (x, y);
    }

    // $FE2D0C-$FE2D34: the hit loop the ROM waits in while the pointer stands on a panel region.
    private static bool InHitLoop(Cpu68000 cpu) => cpu.ProgramCounter is >= 0x00FE_2D0C and <= 0x00FE_2D34;

    /// <summary>
    /// The other route into the region handler, kept as a guard on the framing: a region id byte alone ($F1, the middle
    /// panel region) is dropped by the bit 5 gate at $FE2CA8, but the same id after the $FF event byte - which sets bit 3
    /// and switches the dispatcher to $FE2CBA, where negative bytes go straight to $FE2EA2 - does reach it and the ROM
    /// moves on to its next panel (78 101 -> 103 205 non-white pixels). The mouse does not use this path: its click is
    /// $06, which the hit loop at $FE2D0C turns into the id of the region under the pointer.
    /// </summary>
    [LocalLisaRomFact]
    public void PanelEventByteUnlocksTheRegionHandlerAPlainIdCannot()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        for (int i = 0; i < 3_000_000 && !InPoll(cpu); i++) _ = machine.Machine.RunInstruction();
        Assert.True(InPoll(cpu));
        int before = DarkPixels(machine);
        Assert.Equal(0x60, machine.Bus.Ram[0x2A2]); // bit 5 and bit 6 set: no key handling, no panel event

        Assert.True(machine.TryQueueKey(0xF1));
        _ = machine.Machine.Run(300_000, CancellationToken.None);
        Assert.Equal(before, DarkPixels(machine)); // the id alone is behind the bit 5 gate
        Assert.Equal(0x60, machine.Bus.Ram[0x2A2]);

        Assert.True(machine.TryQueueKey(0xFF));
        Assert.True(machine.TryQueueKey(0xF1));
        _ = machine.Machine.Run(300_000, CancellationToken.None);
        int after = DarkPixels(machine);
        output.WriteLine($"panel event: 02A2=${machine.Bus.Ram[0x2A2]:X2} PC=${cpu.ProgramCounter:X6} dark {before} -> {after}");
        Assert.Equal(0x68, machine.Bus.Ram[0x2A2]); // $FF sets bit 3
        Assert.True(after > before + 20_000, "the region handler has to take the ROM to its next panel");
        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
    }

    /// <summary>
    /// The disk path end to end against the one free 400K image. The panel's own menu model is skipped (see the comment
    /// inside), the controller answers the boot block's READ with block 0 of the medium and the BLU boot block takes over at
    /// $020000: it primes the drive itself, loads blocks 1-73 (<c>MOVEQ #$49,D1</c> at $02003A) into $9C0 and jumps there.
    /// The sector requests travel as (TRACK, SECTOR) pairs of the zone map the boot block selects while $C031 bit 7 is
    /// clear, which is what <see cref="LisaFloppyController"/> inverts back to a block number; the checksum proof below is
    /// that the 74 reads reproduce the bytes the medium was mastered with.
    /// </summary>
    [LocalLisaBootMediaFact]
    public void BootFromTheBluDiskHandsControlToTheLoaderOnTheMedium()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        LisaDiskImage image = LisaDiskImage.Load(File.ReadAllBytes(LocalLisaDiskImageFactAttribute.FindLocalImage()!));
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        Assert.True(machine.Bus.Floppy.Insert(image));

        // The parallel port idles high with nothing attached, which is what the ROM's ProFile probe ($FE1FF0-$FE2132) reads
        // as "no device": with PB1 low it spends millions of cycles in its $120000-iteration timeout instead.
        machine.Bus.ParallelVia.PortBInput = 0x02;

        for (int i = 0; i < 3_000_000 && !InPoll(cpu); i++) _ = machine.Machine.RunInstruction();
        Assert.True(InPoll(cpu), $"The ROM should reach the panel's key poll, PC=${cpu.ProgramCounter:X6}.");

        // The panel's own "start from disk" region is a menu model of its own ($FE2544-$FE2636: the hit test behind the
        // pointer at $486/$488 and the region id $F2 that $FE2636 compares), so this test enters the boot ROM where that
        // path ends - the device scan's floppy branch ($FE1766 CLR.B D0, $FE1774 BRA $FE1BCC) with the first drive.
        cpu.SetRegister("PC", 0x00FE_1BCC);
        cpu.SetRegister("D0", 0x0000_0000);

        bool reachedLoader = false;
        long loaderCycle = 0;
        for (long cycles = 0; cycles < 120_000_000 && !cpu.Halted && !cpu.Shutdown; cycles += 100_000)
        {
            _ = machine.Machine.Run(100_000, CancellationToken.None);
            uint pc = cpu.ProgramCounter;
            if (!reachedLoader && pc is >= 0x0002_0000 and < 0x0002_0200) { reachedLoader = true; loaderCycle = machine.Machine.TotalCpuCycles; }
            if (machine.Bus.Floppy.SectorsRead >= 74) break; // block 0 plus the 73 blocks the loader reads into $9C0
        }

        Assert.True(reachedLoader, "the boot ROM has to jump into block 0 of the medium at $00020000");
        Assert.Equal(74, machine.Bus.Floppy.SectorsRead);

        // The loader checks what it read before it uses it: a CRC-16 (poly $1021, MSB first) over the $9060 bytes at
        // $0009D4 against the word at $0009CA (loop at $000A18). Delivering the wrong blocks cannot pass it.
        int computedCrc = 0;
        for (int address = 0x09D4; address < 0x09D4 + 0x9060; address++)
        {
            computedCrc ^= machine.Bus.Ram[address] << 8;
            for (int bit = 0; bit < 8; bit++)
                computedCrc = (computedCrc & 0x8000) != 0 ? ((computedCrc << 1) ^ 0x1021) & 0xFFFF : (computedCrc << 1) & 0xFFFF;
        }

        int storedCrc = (machine.Bus.Ram[0x09CA] << 8) | machine.Bus.Ram[0x09CB];

        // The loader jumps to $0009C0 and hands over to the program it brought; it keeps executing out of the 37 376 bytes
        // it asked for, inside $0009C0-$0009BBF, without faulting.
        _ = machine.Machine.Run(30_000_000, CancellationToken.None);
        uint endPc = cpu.ProgramCounter;
        output.WriteLine($"loader at cycle {loaderCycle}, sectors={machine.Bus.Floppy.SectorsRead}, crc=${computedCrc:X4} " +
                         $"stored=${storedCrc:X4}, PC=${endPc:X6} cycles={machine.Machine.TotalCpuCycles}");
        Assert.Equal(storedCrc, computedCrc);
        Assert.InRange(endPc, 0x0000_09C0u, 0x0000_9BBFu);
        Assert.False(cpu.Shutdown);
    }

    private static uint ReadLong(AppleLisaMachine machine, int address) =>
        (uint)((machine.Bus.Ram[address] << 24) | (machine.Bus.Ram[address + 1] << 16) | (machine.Bus.Ram[address + 2] << 8) |
               machine.Bus.Ram[address + 3]);

    private static void WriteLong(AppleLisaMachine machine, int address, uint value)
    {
        machine.Bus.Ram[address] = (byte)(value >> 24);
        machine.Bus.Ram[address + 1] = (byte)(value >> 16);
        machine.Bus.Ram[address + 2] = (byte)(value >> 8);
        machine.Bus.Ram[address + 3] = (byte)value;
    }

    // The chip's packed BCD: the high nibble holds the tens.
    private static int FromPackedBcd(byte value) => (value >> 4) * 10 + (value & 0x0F);

    private static int DarkPixels(AppleLisaMachine machine)
    {
        machine.RefreshFrame();
        uint[] pixels = new uint[AppleLisaProfile.Width * AppleLisaProfile.Height];
        machine.CopyFrameTo(pixels);
        int dark = 0;
        foreach (uint pixel in pixels) if ((pixel & 0x00FF_FFFF) != 0x00FF_FFFF) dark++;
        return dark;
    }

    // $FE2DBE-$FE2DD6: the whole poll routine (save A0, IFR read, CA1 test, ORA read, restore, RTS), so that the
    // cycle-sliced CPU's mid-instruction PC never looks like a departure from the loop.
    private static bool InPoll(Cpu68000 cpu) => cpu.ProgramCounter is >= 0x00FE_2DBE and <= 0x00FE_2DD6;
}

/// <summary>The two optional local images the disk-boot test needs: the boot ROM and the BLU 400K medium.</summary>
public sealed class LocalLisaBootMediaFactAttribute : FactAttribute
{
    public LocalLisaBootMediaFactAttribute()
    {
        if (LocalLisaRomFactAttribute.FindLocalRom() is null) Skip = "Optional local Apple Lisa boot ROM is not present.";
        else if (LocalLisaDiskImageFactAttribute.FindLocalImage() is null) Skip = "Optional local Apple Lisa 400K disk image is not present.";
    }
}

public sealed class LocalLisaRomFactAttribute : FactAttribute
{
    public LocalLisaRomFactAttribute()
    {
        if (FindLocalRom() is null) Skip = "Optional local Apple Lisa boot ROM is not present.";
    }

    internal static string? FindLocalRom()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "applelisa", "boot_h.rom");
            if (File.Exists(candidate) && new FileInfo(candidate).Length == 0x4000) return candidate;
        }

        return null;
    }
}
