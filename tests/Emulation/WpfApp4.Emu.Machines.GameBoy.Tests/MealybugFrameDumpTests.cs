using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class MealybugDumpFactAttribute : FactAttribute
{
    public MealybugDumpFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_MEALYBUG_DIR") is null
            || Environment.GetEnvironmentVariable("WPFAPP_MEALYBUG_DUMP") is null)
            Skip = "Set WPFAPP_MEALYBUG_DIR and WPFAPP_MEALYBUG_DUMP to dump reference frames.";
    }
}

public sealed class MealybugFrameDumpTests
{
    [MealybugDumpFact]
    public void DumpFramesAtSoftwareBreakpoint()
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_MEALYBUG_DIR")!;
        string output = Environment.GetEnvironmentVariable("WPFAPP_MEALYBUG_DUMP")!;
        Directory.CreateDirectory(output);
        int models = Environment.GetEnvironmentVariable("WPFAPP_MEALYBUG_DMG_B_PROBE") == "1" ? 4 : 3;
        foreach (string file in Directory.GetFiles(directory, "*.gb"))
        for (int model = 0; model < models; model++)
        {
            string suffix = model switch { 0 => "dmg_blob", 1 => "cgb_c", 2 => "cgb_d", _ => "dmg_b" };
            string stem = Path.GetFileNameWithoutExtension(file) + "_" + suffix;
            if (!File.Exists(Path.Combine(directory, stem + ".png"))) continue;
            GameBoyMachine machine = new(File.ReadAllBytes(file), isCgb: model is 1 or 2, cgbRevisionC: model == 1);
            while (machine.TotalTCycles < 15_000_000)
            {
                uint pc = machine.Cpu.ProgramCounter;
                if (pc < 0x8000 && machine.Bus.Read((ushort)pc) == 0x40) break;
                machine.StepInstruction();
            }
            if (machine.TotalTCycles >= 15_000_000)
            {
                File.WriteAllText(Path.Combine(output, stem + ".timeout"), "Breakpoint not reached within 15 million T-cycles");
                continue;
            }
            uint[] pixels = new uint[160 * 144];
            machine.CopyFrameTo(pixels);
            byte[] rgb = new byte[pixels.Length * 3];
            for (int i = 0; i < pixels.Length; i++)
            {
                rgb[i * 3] = (byte)(pixels[i] >> 16);
                rgb[i * 3 + 1] = (byte)(pixels[i] >> 8);
                rgb[i * 3 + 2] = (byte)pixels[i];
            }
            File.WriteAllBytes(Path.Combine(output, stem + ".rgb"), rgb);
        }
    }
}
