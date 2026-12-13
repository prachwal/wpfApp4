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
