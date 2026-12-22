using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcAtWarmResetTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void KeyboardControllerReset_ReturnsCpuToRealModeWithoutClearingCmosOrRam(bool writeOutputPort)
    {
        var directory = Directory.CreateTempSubdirectory("wpfapp4-at-reset-");
        try
        {
            var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
            var built = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(), new PcAtHardware(CmosDirectory: directory.FullName));
            var bus = (AtBus)built.Machine.Bus;
            var cpu = (Cpu80286)built.Machine.Cpu;
            bus.Out(0x70, 0x0F);
            bus.Out(0x71, 0x0A); // BIOS shutdown status for protected-mode return
            bus.Write(0x700, 0x5A);
            byte[] program = writeOutputPort
                ? [0xB0, 0xD1, 0xE6, 0x64, 0xB0, 0x03, 0xE6, 0x60, 0xB0, 0xD1, 0xE6, 0x64, 0xB0, 0x02, 0xE6, 0x60]
                : [0xB0, 0xFE, 0xE6, 0x64];
            for (var i = 0; i < program.Length; i++) bus.Write(0x500u + (uint)i, program[i]);
            cpu.SetRegister("CS", 0);
            cpu.SetRegister("IP", 0x500);
            cpu.SetRegister("MSW", 1);
            for (var i = 0; i < (writeOutputPort ? 8 : 2); i++) cpu.Step();
            Assert.Equal(0, cpu.GetRegister("MSW") & 1);
            Assert.Equal(0xF000, cpu.GetRegister("CS"));
            Assert.Equal(0xFFF0, cpu.GetRegister("IP"));
            Assert.Equal(0x5A, bus.Read(0x700));
            bus.Out(0x70, 0x0F);
            Assert.Equal(0x0A, bus.In(0x71));
        }
        finally { directory.Delete(recursive: true); }
    }
}
