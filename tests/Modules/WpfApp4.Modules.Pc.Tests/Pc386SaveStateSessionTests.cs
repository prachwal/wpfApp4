using System.IO;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class Pc386SaveStateSessionTests
{
    [Fact]
    public void SaveState_With486Dx2_RestoresIntegratedFpuAndCpu()
    {
        string folder = Directory.CreateTempSubdirectory("pc486-state").FullName;
        try
        {
            string biosPath = Path.Combine(folder, "bios.bin");
            string romPath = Path.Combine(folder, "vga.bin");
            byte[] bios = new byte[0x10000];
            Array.Fill(bios, (byte)0xF4);
            new byte[] { 0xD9, 0xE8, 0xD9, 0xE8, 0xF4 }.CopyTo(bios, 0xE000);
            new byte[] { 0xEA, 0x00, 0xE0, 0x00, 0xF0 }.CopyTo(bios, 0xFFF0);
            File.WriteAllBytes(biosPath, bios);
            byte[] rom = new byte[512];
            rom[0] = 0x55; rom[1] = 0xAA;
            File.WriteAllBytes(romPath, rom);
            using PcEmulatorSession session = new(name => name == PcEmulatorSession.Bios386File ? biosPath
                : name == PcEmulatorSession.VgaOptionRomFile ? romPath : null);
            Assert.True(session.SelectProfile("pc486dx2-vga"));
            session.PowerCycle();
            session.StepInstruction();
            session.StepInstruction();
            byte[] bytes = session.SaveState();
            PcSaveState saved = PcSaveState.Deserialize(bytes);
            Assert.Equal(PcSaveState.Pc386Version, saved.Version);
            Assert.NotNull(saved.AtBus!.Cd);
            Assert.NotNull(saved.AtBus.Fpu387);
            Assert.Equal(1.0, saved.AtBus.Fpu387.Core.State.Stack[7]);
            session.StepInstruction();
            session.LoadState(bytes);
            PcSaveState restored = PcSaveState.Deserialize(session.SaveState());
            Assert.Equal(saved.TotalCycles, session.TotalCycles);
            Assert.Equal(saved.Cpu.State, restored.Cpu.State);
            Assert.Equal(saved.AtBus.Fpu387.Core.State.Stack, restored.AtBus!.Fpu387!.Core.State.Stack);
            Assert.Equal(saved.AtBus.Fpu387.BusyCycles, restored.AtBus.Fpu387.BusyCycles);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
