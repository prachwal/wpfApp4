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

        Assert.True(machine.TryQueueKey(LisaKeyboard.Event(0, 1)));
        bool leftPoll = false;
        for (int i = 0; i < 20_000 && !leftPoll; i++)
        {
            _ = machine.Machine.RunInstruction();
            leftPoll = !InPoll(cpu);
        }

        output.WriteLine($"instructions={instructions} PC=${cpu.ProgramCounter:X6} leftPoll={leftPoll} queued={machine.Bus.Cops.QueuedKeys}");
        Assert.True(leftPoll, "The ISR has to consume the key and leave the CA1 poll.");
        Assert.Equal(0, machine.Bus.Cops.QueuedKeys);
        Assert.Equal(LisaKeyboard.Event(0, 1), machine.Bus.CopsVia.PortAInput);
        Assert.Equal(0x00, machine.Bus.CopsVia.Read(13) & 0x02); // the ORA read cleared the CA1 flag
        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
    }

    // $FE2DBE-$FE2DD6: the whole poll routine (save A0, IFR read, CA1 test, ORA read, restore, RTS), so that the
    // cycle-sliced CPU's mid-instruction PC never looks like a departure from the loop.
    private static bool InPoll(Cpu68000 cpu) => cpu.ProgramCounter is >= 0x00FE_2DBE and <= 0x00FE_2DD6;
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
