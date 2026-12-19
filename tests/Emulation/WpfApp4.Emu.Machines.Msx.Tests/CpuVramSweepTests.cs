using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.V9938;

namespace WpfApp4.Emu.Machines.Msx.Tests;

public sealed class CpuVramSweepFactAttribute : FactAttribute
{
    public CpuVramSweepFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WPFAPP_MSX_CPU_SWEEP_COM")))
            Skip = "Set WPFAPP_MSX_CPU_SWEEP_COM to the built CPUVDP.COM.";
    }
}

public sealed class CpuVramSweepTests
{
    [CpuVramSweepFact]
    public void SweepRunsAndRestoresTestBytesAndRegisters()
    {
        byte[] image = File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP_MSX_CPU_SWEEP_COM")!);
        var bus = new ProbeBus();
        image.CopyTo(bus.Memory, 0x100);
        bus.Memory[0x100 + image.Length + 16] = 0;
        bus.Vdp.Vram[0x3000] = 0x12;
        bus.Vdp.Vram[0x3001] = 0x34;
        bus.Vdp.Vram[0x1800] = 0x56;
        bus.Vdp.Vram[0x11800] = 0x78;
        bus.Memory[5] = 0xC9; // BDOS return; the test intercepts function 2.
        var cpu = new CpuZ80(bus, bus) { M1Wait = true };
        cpu.SetRegister("PC", 0x100);
        cpu.SetRegister("SP", 0xF000);
        int prefix = 0;
        cpu.PortAccessStarting = t => { bus.Advance(t - prefix); prefix = t; };
        var output = new StringBuilder();
        const long limit = 130_000_000;
        while (cpu.ProgramCounter != 0 && bus.Cycles < limit)
        {
            if (cpu.ProgramCounter == 5)
            {
                Assert.Equal(2, cpu.GetRegister("C"));
                output.Append((char)cpu.GetRegister("E"));
            }
            prefix = 0;
            int cycles = cpu.Step().Cycles;
            Assert.True(cycles > 0);
            bus.Advance(cycles - prefix);
        }
        Assert.True(bus.Cycles < limit, "Probe timed out.");
        string[] lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(577, lines.Length);
        Assert.Equal("screen,r8_mask,nops,phase,first,second", lines[0]);
        Assert.Equal(576, lines.Skip(1).Distinct().Count());
        Assert.Contains("5,0,8,0,A5,A5", lines);
        Assert.Contains("8,2,8,7,A5,A5", lines);
        Assert.Contains(lines.Skip(1), line => line.EndsWith(",A5,00", StringComparison.Ordinal));
        Assert.Equal(0x12, bus.Vdp.Vram[0x3000]);
        Assert.Equal(0x34, bus.Vdp.Vram[0x3001]);
        Assert.Equal(0x56, bus.Vdp.Vram[0x1800]);
        Assert.Equal(0x78, bus.Vdp.Vram[0x11800]);
        Assert.Equal(0, bus.Vdp.Registers[0]);
        Assert.Equal(0, bus.Vdp.Registers[1]);
        Assert.Equal(0, bus.Vdp.Registers[8]);
        string? outputPath = Environment.GetEnvironmentVariable("WPFAPP_MSX_CPU_SWEEP_OUTPUT");
        if (!string.IsNullOrEmpty(outputPath)) File.WriteAllText(outputPath, output.ToString());
    }

    private sealed class ProbeBus : IBus, IPortBus
    {
        public byte[] Memory { get; } = new byte[65536];
        public V9938 Vdp { get; } = new();
        public long Cycles { get; private set; }
        public byte Read(uint address) => Memory[(ushort)address];
        public void Write(uint address, byte value) => Memory[(ushort)address] = value;
        public byte In(ushort port) => Vdp.Read(port);
        public void Out(ushort port, byte value) => Vdp.Write(port, value);

        public void Advance(int cycles)
        {
            long end = Cycles + cycles;
            while (Cycles < end)
            {
                int step = (int)Math.Min(end - Cycles, 228 - Cycles % 228);
                Vdp.Advance(step);
                Cycles += step;
                if (Cycles % 228 == 0) Vdp.Scanline((int)(Cycles / 228 % 262));
            }
        }
    }
}
