using System.Buffers.Binary;
using System.Text;
using Moq;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Fpu387DosAcceptanceTests
{
    [DosExeFact("FPU387.EXE")]
    public void DosExecutable_ShouldPrint387OkAndExit()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "tools", "pctest", "FPU387.EXE"))) root = root.Parent;
        root.Should().NotBeNull();
        var image = File.ReadAllBytes(Path.Combine(root!.FullName, "tools", "pctest", "FPU387.EXE"));
        BinaryPrimitives.ReadUInt16LittleEndian(image).Should().Be(0x5A4D);
        var headerBytes = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(8)) * 16;
        var moduleBytes = image.AsSpan(headerBytes).ToArray();
        var bus = new Ram();
        const ushort loadSegment = 0x1000;
        const uint loadAddress = loadSegment * 16u;
        moduleBytes.CopyTo(bus.Memory, (int)loadAddress);

        var relocationCount = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(6));
        var relocationOffset = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(24));
        for (var i = 0; i < relocationCount; i++)
        {
            var entry = image.AsSpan(relocationOffset + i * 4, 4);
            var offset = BinaryPrimitives.ReadUInt16LittleEndian(entry);
            var segment = BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]);
            var address = loadAddress + (uint)segment * 16 + offset;
            Write16(bus, address, (ushort)(Read16(bus, address) + loadSegment));
        }

        var initialIp = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(20));
        var initialCs = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(22));
        var initialSp = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(16));
        var initialSs = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(14));
        var cs = (ushort)(loadSegment + initialCs);
        var ss = (ushort)(loadSegment + initialSs);
        var psp = (ushort)(loadSegment - 0x10);
        var cpu = new Cpu80386(bus, Mock.Of<IPortBus>());
        cpu.AttachCoprocessor(new Fpu80387(new Fpu8087State(), bus, cpu));
        cpu.State.CS = cs; cpu.State.CsCache = new(cs, (uint)cs << 4, 0xFFFF, 0x9B, false, false, true);
        cpu.State.SS = ss; cpu.State.SsCache = new(ss, (uint)ss << 4, 0xFFFF, 0x93, false, false, true);
        cpu.State.DS = cpu.State.ES = psp;
        cpu.State.DsCache = cpu.State.EsCache = new(psp, (uint)psp << 4, 0xFFFF, 0x93, false, false, true);
        cpu.State.EIP = initialIp; cpu.State.ESP = initialSp; cpu.State.EFLAGS = 2;

        bus.Memory[0x84] = 0x00; bus.Memory[0x85] = 0x02;
        bus.Memory[0x86] = 0x00; bus.Memory[0x87] = 0x20;
        bus.Memory[0x20200] = 0xCF;

        var output = new StringBuilder();
        byte? exitCode = null;
        for (var i = 0; i < 100_000 && exitCode is null && !cpu.Halted && !cpu.Shutdown; i++)
        {
            if (cpu.ProgramCounter == 0x20200)
            {
                var function = cpu.GetRegister("AH");
                if (function == 0x4C) { exitCode = (byte)cpu.GetRegister("AL"); break; }
                if (function == 0x09)
                {
                    var address = (uint)cpu.GetRegister("DS") * 16 + (ushort)cpu.GetRegister("DX");
                    for (var n = 0; n < 256 && bus.Read(address) is var value && value != '$'; n++, address++)
                        output.Append((char)value);
                }
            }
            cpu.Step();
        }

        exitCode.HasValue.Should().BeTrue($"DOS executable timed out; output={output}; PC={cpu.ProgramCounter:X8} CS={cpu.State.CS:X4} EIP={cpu.State.EIP:X8}");
        output.ToString().Should().Be("387 OK\r\n");
        exitCode!.Value.Should().Be(0);
    }

    private static ushort Read16(Ram bus, uint address) => (ushort)(bus.Read(address) | bus.Read(address + 1) << 8);

    private static void Write16(Ram bus, uint address, ushort value)
    {
        bus.Write(address, (byte)value); bus.Write(address + 1, (byte)(value >> 8));
    }

    private sealed class Ram : IBus
    {
        public byte[] Memory { get; } = new byte[1 << 20];
        public byte Read(uint address) => Memory[address % (uint)Memory.Length];
        public void Write(uint address, byte value) => Memory[address % (uint)Memory.Length] = value;
    }
}
