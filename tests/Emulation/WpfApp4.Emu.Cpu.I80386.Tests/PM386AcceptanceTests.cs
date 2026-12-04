using System.Buffers.Binary;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class PM386AcceptanceTests
{
    [DosExeFact("PM386.EXE")]
    public void Pm386DosExecutable_ShouldDisplayPm32OkAfterProtectedModeChecks()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "tools", "pctest", "PM386.EXE"))) root = root.Parent;
        root.Should().NotBeNull();
        var path = Path.Combine(root!.FullName, "tools", "pctest", "PM386.EXE");
        var image = File.ReadAllBytes(path);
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

        for (var i = 0; i < 100_000 && !cpu.Halted && !cpu.Shutdown; i++)
            cpu.Step();

        var text = new string(Enumerable.Range(0, 7).Select(i => (char)bus.Read(0xB8000 + (uint)i * 2)).ToArray());
        text.Should().Be("PM32 OK", $"PC={cpu.ProgramCounter:X8} CR0={cpu.State.CR0:X8} shutdown={cpu.Shutdown}");
        cpu.Shutdown.Should().BeFalse();
        cpu.Halted.Should().BeTrue();
        bus.Read(0x100000).Should().Be((byte)'P');
        bus.Read(0x100001).Should().Be((byte)'M');
        cpu.State.TrSelector.Should().Be(0x30);
    }

    private static ushort Read16(Ram bus, uint address) => (ushort)(bus.Read(address) | bus.Read(address + 1) << 8);
    private static void Write16(Ram bus, uint address, ushort value)
    {
        bus.Write(address, (byte)value); bus.Write(address + 1, (byte)(value >> 8));
    }

    private sealed class Ram : IBus
    {
        public byte[] Memory { get; } = new byte[2 * 1024 * 1024];
        public byte Read(uint address) => Memory[address % (uint)Memory.Length];
        public void Write(uint address, byte value) => Memory[address % (uint)Memory.Length] = value;
    }
}
