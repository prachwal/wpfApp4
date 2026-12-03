using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

/// <summary>Diagnostyka: wynik testu długości kolejki prefetch (program .COM z %TEMP%\q.com) na Cpu8086 jako 8088/8086, z i bez dokładnego czasowania.</summary>
[Trait("Category", "Slow")]
public sealed class QueueProbeTests
{
    private sealed class Ram : IBus, IPortBus
    {
        public readonly byte[] Mem = new byte[0x100000];
        public byte Read(uint address) => Mem[address & 0xFFFFF];
        public void Write(uint address, byte value) => Mem[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    [Fact]
    public void QueueProbe()
    {
        var path = Environment.GetEnvironmentVariable("WPFAPP_QPROBE");
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        var code = File.ReadAllBytes(path);
        var sb = new StringBuilder();
        foreach (var is8088 in new[] { true, false })
        foreach (var exact in new[] { false, true })
        {
            var ram = new Ram();
            Array.Copy(code, 0, ram.Mem, 0x100, code.Length);
            var cpu = new Cpu8086(ram, ram, is8088, exact);
            cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("ES", 0); cpu.SetRegister("SS", 0x200); cpu.SetRegister("SP", 0xFFF0); cpu.SetRegister("IP", 0x100);
            for (var i = 0; i < 2000 && !cpu.Halted; i++) cpu.Step();
            sb.AppendLine(CultureInfo.InvariantCulture, $"{(is8088 ? "8088" : "8086")} exact={exact} AX={cpu.GetRegister("AX"):X4} halted={cpu.Halted}");
        }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "qprobe.txt"), sb.ToString());
    }
}
