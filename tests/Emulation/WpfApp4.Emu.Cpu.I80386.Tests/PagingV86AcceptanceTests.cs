using System.Buffers.Binary;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class PagingV86AcceptanceTests
{
    [DosExeTheory("PAGING.EXE", "V86.EXE")]
    [InlineData("PAGING.EXE", "PAGING OK")]
    [InlineData("V86.EXE", "V86 OK")]
    public void DosExecutable_ShouldCompleteHeadlessAcceptanceProgram(string fileName, string expected)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "tools", "pctest", fileName))) root = root.Parent;
        root.Should().NotBeNull();
        var image = File.ReadAllBytes(Path.Combine(root!.FullName, "tools", "pctest", fileName));
        image.Length.Should().BeGreaterThan(28);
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
            var value = Read16(bus, address);
            Write16(bus, address, (ushort)(value + loadSegment));
        }

        var initialIp = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(20));
        var initialCs = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(22));
        var initialSp = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(16));
        var initialSs = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(14));
        var cs = (ushort)(loadSegment + initialCs);
        var ss = (ushort)(loadSegment + initialSs);
        var psp = (ushort)(loadSegment - 0x10);
        var ports = new Moq.Mock<IPortBus>();
        ports.Setup(x => x.In(It.IsAny<ushort>())).Returns((byte)0);
        var cpu = new Cpu80386(bus, ports.Object);
        cpu.State.CS = cs; cpu.State.CsCache = new(cs, (uint)cs << 4, 0xFFFF, 0x9B, false, false, true);
        cpu.State.SS = ss; cpu.State.SsCache = new(ss, (uint)ss << 4, 0xFFFF, 0x93, false, false, true);
        cpu.State.DS = cpu.State.ES = psp;
        cpu.State.DsCache = cpu.State.EsCache = new(psp, (uint)psp << 4, 0xFFFF, 0x93, false, false, true);
        cpu.State.EIP = initialIp; cpu.State.ESP = initialSp; cpu.State.EFLAGS = 2;

        var trace = new Queue<string>();
        for (var i = 0; i < 500_000 && !cpu.Halted && !cpu.Shutdown; i++)
        {
            var previousCs = cpu.State.CS;
            var address = unchecked(cpu.State.CsCache.Base + cpu.State.EIP);
            trace.Enqueue($"{cpu.State.CS:X4}:{cpu.State.EIP:X8}={bus.Read(address):X2}{bus.Read(address + 1):X2}{bus.Read(address + 2):X2}");
            if (trace.Count > 16) trace.Dequeue();
            cpu.Step();
            if (previousCs != 0 && cpu.State.CS == 0) break;
            if (cpu.State.CS == 0 && cpu.State.EIP > 0x400) break;
        }

        var text = new string(Enumerable.Range(0, 12)
            .Select(i => (char)bus.Read(0xB8000 + (uint)i * 2)).ToArray());
        var pde0 = Read32(bus, cpu.State.CR3);
        var pte0 = Read32(bus, pde0 & 0xFFFFF000);
        var pte10 = Read32(bus, (pde0 & 0xFFFFF000) + 0x10 * 4);
        text[..expected.Length].Should().Be(expected, $"screen={text} EXE={fileName} PC={cpu.ProgramCounter:X8} CS={cpu.State.CS:X4} EIP={cpu.State.EIP:X8} SS={cpu.State.SS:X4} ESP={cpu.State.ESP:X8} EFLAGS={cpu.State.EFLAGS:X8} CR0={cpu.State.CR0:X8} CR2={cpu.State.CR2:X8} CR3={cpu.State.CR3:X8} PDE0={pde0:X8} PTE0={pte0:X8} PTE10={pte10:X8} GDTR={cpu.State.GdtrBase:X8}+{cpu.State.GdtrLimit:X4} IDTR={cpu.State.IdtrBase:X8}+{cpu.State.IdtrLimit:X4} TR={cpu.State.TrSelector:X4}/{cpu.State.TrCache.Base:X8}+{cpu.State.TrCache.Limit:X4} EAX={cpu.State.EAX:X8} ECX={cpu.State.ECX:X8} ESI={cpu.State.ESI:X8} EDI={cpu.State.EDI:X8} ESBASE={cpu.State.EsCache.Base:X8} shutdown={cpu.Shutdown}; trace={string.Join(',', trace)}");
        cpu.Shutdown.Should().BeFalse();
        cpu.Halted.Should().BeTrue();
    }

    private static ushort Read16(Ram bus, uint address) => (ushort)(bus.Read(address) | bus.Read(address + 1) << 8);
    private static uint Read32(Ram bus, uint address) => Read16(bus, address) | ((uint)Read16(bus, address + 2) << 16);
    private static void Write16(Ram bus, uint address, ushort value)
    {
        bus.Write(address, (byte)value); bus.Write(address + 1, (byte)(value >> 8));
    }

    private sealed class Ram : IBus
    {
        public byte[] Memory { get; } = new byte[16 * 1024 * 1024];
        public byte Read(uint address) => Memory[address % (uint)Memory.Length];
        public void Write(uint address, byte value) => Memory[address % (uint)Memory.Length] = value;
    }
}
