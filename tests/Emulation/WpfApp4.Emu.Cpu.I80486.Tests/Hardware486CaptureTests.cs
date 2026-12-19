using System.Buffers.Binary;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Local486CaptureFactAttribute : FactAttribute
{
    public Local486CaptureFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_I486_CAPTURE") is null)
            Skip = "Set WPFAPP_I486_CAPTURE to I486V1.DAT captured on a physical 486.";
    }
}

public sealed class Local486ProgramFactAttribute : FactAttribute
{
    public Local486ProgramFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_I486_PROGRAM") is null)
            Skip = "Set WPFAPP_I486_PROGRAM to the generated COM program.";
    }
}

public sealed class Local486PageFaultFactAttribute : FactAttribute
{
    public Local486PageFaultFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_I486_PF_CAPTURE") is null)
            Skip = "Set WPFAPP_I486_PF_CAPTURE to I486PF.DAT captured on a physical 486.";
    }
}

public sealed class Local486PageReadFactAttribute : FactAttribute
{
    public Local486PageReadFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_I486_PN_CAPTURE") is null)
            Skip = "Set WPFAPP_I486_PN_CAPTURE to I486PN.DAT captured on a physical 486.";
    }
}

public sealed class Hardware486CaptureTests
{
    private static readonly uint[] Inputs = [0, 1, 0x7fffffff, 0x80000000, 0xffffffff, 0x12345678];
    private static readonly uint[] MemoryInputs = [0, 0xffffffff];

    [Fact]
    public void CaptureLayoutRejectsMissingOrDuplicatedCases()
    {
        byte[] data = new byte[8 + 4 * Inputs.Length * Inputs.Length * MemoryInputs.Length * 32];
        "I486V1"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(6), (ushort)((data.Length - 8) / 32));
        int offset = 8;
        for (byte operation = 5; operation <= 8; operation++)
        foreach (uint eax in Inputs)
        foreach (uint ebx in Inputs)
        foreach (uint ecx in MemoryInputs)
        {
            data[offset] = operation;
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset + 4), eax);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset + 8), ebx);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset + 12), ecx);
            offset += 32;
        }
        ValidateCaptureLayout(data);
        Assert.Throws<Xunit.Sdk.EqualException>(() => ValidateCaptureLayout(data[..^32]));
        data[8 + 32 + 12] = 0;
        Assert.Throws<Xunit.Sdk.EqualException>(() => ValidateCaptureLayout(data));
    }

    [Fact]
    public void ReplayKnownResults()
    {
        Check(0, 0x12345678, 2, 7, 0x78563412, 2, 7, 0);
        Check(1, 1, 2, 7, 3, 1, 7, 4);
        Check(2, 1, 1, 7, 1, 7, 7, 0x44);
    }

    [Fact]
    public void ReplayMemoryResults()
    {
        Check(3, 1, 2, 7, 1, 7, 9, 4);
        Check(4, 7, 2, 7, 7, 2, 2, 0x44);
        Check(4, 1, 2, 7, 7, 2, 7, 0x95);
        Check(7, 1, 2, 7, 1, 7, 9, 4);
        Check(8, 7, 2, 7, 7, 2, 2, 0x44);
        Check(11, 1, 2, 7, 1, 7, 9, 4);
        Check(12, 1, 2, 7, 7, 2, 7, 0x95);
    }

    [Local486CaptureFact]
    public void ReplayPhysical486Capture()
    {
        byte[] data = File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP_I486_CAPTURE")!);
        Replay(data);
    }

    [Local486PageFaultFact]
    public void ValidatePhysicalPageFaultCapture()
        => ValidatePageFaultRecord(File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP_I486_PF_CAPTURE")!));

    [Local486PageReadFact]
    public void ValidatePhysicalPageReadCapture()
        => ValidatePageReadRecord(File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP_I486_PN_CAPTURE")!));

    [Local486ProgramFact]
    public void CaptureProgramRunsToDosWrite()
    {
        byte[] program = File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP_I486_PROGRAM")!);
        RunCaptureProgram(program, Cpu80386Model.I80486DX);
        if (program.AsSpan().IndexOf("I486ID.DAT\0"u8) >= 0)
            RunCaptureProgram(program, Cpu80386Model.I80486DX2);
    }

    private static void RunCaptureProgram(byte[] program, Cpu80386Model model)
    {
        int dataOffset = program.AsSpan().IndexOf("I486V1"u8);
        Assert.True(dataOffset > 0);
        byte[] initial = program[dataOffset..];
        int length = 8 + BinaryPrimitives.ReadUInt16LittleEndian(initial.AsSpan(6)) * 32;
        bool protectedProgram = program.AsSpan().StartsWith(new byte[] { 0x8c, 0xc8, 0x8e, 0xd8 });
        bool pagingProgram = program.AsSpan().IndexOf("I486PG"u8) >= 0;
        int faultRecord = program.AsSpan().IndexOf("I486PF\u0001\0"u8);
        bool readFaultProgram = program.AsSpan().IndexOf("I486PN.DAT\0"u8) >= 0;
        bool identify = program.AsSpan().IndexOf("I486ID.DAT\0"u8) >= 0;
        const ushort segment = 0x1200;
        const uint programBase = (uint)segment << 4;
        Bus bus = new();
        for (int i = 0; i < program.Length; i++) bus.Write(programBase + 0x100u + (uint)i, program[i]);
        Cpu80386 cpu = new(bus, new Ports(), model);
        cpu.SetRegister("CS", segment); cpu.SetRegister("DS", segment); cpu.SetRegister("SS", segment);
        cpu.SetRegister("SP", 0xfffe); cpu.SetRegister("EIP", 0x100);
        cpu.State.GdtrBase = 0x12345678; cpu.State.GdtrLimit = 0x123;
        cpu.State.IdtrBase = 0x12345678; cpu.State.IdtrLimit = 0x234;
        cpu.State.CR3 = 0x4000;
        bool enteredProtected = false, enteredPaging = false, pagingVerified = false;
        int pageFaults = 0;
        for (int i = 0; i < 10_000 && bus.Read(cpu.ProgramCounter) != 0xcd; i++)
        {
            uint pc = cpu.ProgramCounter;
            cpu.Step();
            if (faultRecord >= 0 && cpu.LastFaultVector == 14) pageFaults++;
            else Assert.True(cpu.LastFaultVector is null, $"Fault {cpu.LastFaultVector} at {pc:X}");
            enteredProtected |= cpu.Default32BitCode && cpu.State.CS == 8 && cpu.State.DS == 16;
            enteredPaging |= (cpu.State.CR0 & 0x80000000) != 0;
            if (pagingProgram && (cpu.State.CR0 & 0x80000000) != 0)
            {
                uint directory = cpu.State.CR3 & 0xfffff000;
                uint table = Read32(bus, directory) & 0xfffff000;
                uint dataPage = (programBase + 0x100u + (uint)dataOffset) >> 12;
                pagingVerified |= (bus.Read(directory) & 0x20) != 0
                    && (bus.Read(table + dataPage * 4) & 0x60) == 0x60;
            }
        }
        Assert.Null(cpu.LastFaultVector);
        Assert.True(bus.Read(cpu.ProgramCounter) == 0xcd,
            $"Did not reach DOS write: PC={cpu.ProgramCounter:X}, EIP={cpu.State.EIP:X}, CR0={cpu.State.CR0:X}, CS={cpu.State.CS:X}");
        if (protectedProgram)
        {
            Assert.True(enteredProtected);
            Assert.Equal(0u, cpu.State.CR0 & 1);
            Assert.Equal(segment, cpu.State.CS); Assert.Equal(segment, cpu.State.DS); Assert.Equal(segment, cpu.State.SS);
            Assert.Equal(0x12345678u, cpu.State.GdtrBase); Assert.Equal(0x123, cpu.State.GdtrLimit);
            Assert.Equal(0x12345678u, cpu.State.IdtrBase); Assert.Equal(0x234, cpu.State.IdtrLimit);
            Assert.Equal(pagingProgram, enteredPaging);
            if (pagingProgram)
            {
                Assert.True(pagingVerified);
                Assert.Equal(0x4000u, cpu.State.CR3);
            }
            if (faultRecord >= 0)
            {
                uint record = programBase + 0x100u + (uint)faultRecord;
                Assert.Equal(readFaultProgram ? 2 : 1, pageFaults);
                Assert.Equal(readFaultProgram ? 0u : 3u, Read32(bus, record + 8));
                uint address = Read32(bus, record + 12), eip = Read32(bus, record + 16);
                Assert.Equal(0u, address & 0xfff);
                Assert.InRange(address, programBase, programBase + 0xffff);
                Assert.Equal(readFaultProgram ? 0x8a : 0xc6, bus.Read(programBase + eip));
                Assert.Equal(readFaultProgram ? 0x47 : 0x07, bus.Read(programBase + eip + 1));
                Assert.Equal(1u, Read32(bus, record + 20));
                Assert.Equal(0, bus.Read(record + 24)); Assert.Equal(0x5a, bus.Read(record + 25));
                Assert.Equal(0u, cpu.State.CR0 & 0x80010000);
            }
        }
        byte[] captured = new byte[length];
        for (int i = 0; i < length; i++) captured[i] = bus.Read(programBase + (uint)(0x100 + dataOffset + i));
        Replay(captured);
        Dictionary<string, byte[]> files = RunDosOutput(cpu, bus);
        Assert.Equal(captured, files["I486V1.DAT"]);
        Assert.Equal((readFaultProgram ? 3 : faultRecord >= 0 ? 2 : 1) + (identify ? 1 : 0), files.Count);
        if (identify)
        {
            byte[] identity = files["I486ID.DAT"];
            Assert.Equal(32, identity.Length);
            Assert.True(identity.AsSpan(0, 6).SequenceEqual("I486ID"u8));
            if (model == Cpu80386Model.I80486DX2)
            {
                Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(identity.AsSpan(8)));
                Assert.True(identity.AsSpan(12, 12).SequenceEqual("GenuineIntel"u8));
                Assert.Equal(0x430u, BinaryPrimitives.ReadUInt32LittleEndian(identity.AsSpan(24)));
            }
            else Assert.True(identity.AsSpan(8).IndexOfAnyExcept((byte)0) < 0);
        }
        if (faultRecord >= 0) ValidatePageFaultRecord(files["I486PF.DAT"]);
        if (readFaultProgram)
        {
            byte[] data = files["I486PN.DAT"];
            ValidatePageReadRecord(data);
            Assert.Equal(files["I486PF.DAT"][12..16], data[12..16]);
        }
    }

    private static void ValidatePageReadRecord(byte[] data)
    {
        Assert.Equal(26, data.Length);
        Assert.True(data.AsSpan(0, 8).SequenceEqual("I486PF\u0001\0"u8));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)));
        uint address = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        Assert.Equal(0u, address & 0xfff);
        Assert.InRange(address, 0x1000u, 0xfffffu);
        Assert.InRange(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16)), 0x100u, 0xffffu);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20)));
        Assert.Equal(0, data[24]); Assert.Equal(0x5a, data[25]);
    }

    private static void ValidatePageFaultRecord(byte[] data)
    {
        Assert.Equal(26, data.Length);
        Assert.True(data.AsSpan(0, 8).SequenceEqual("I486PF\u0001\0"u8));
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)));
        uint address = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        uint eip = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
        Assert.Equal(0u, address & 0xfff);
        Assert.InRange(address, 0x1000u, 0xfffffu);
        Assert.InRange(eip, 0x100u, 0xffffu);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20)));
        Assert.Equal(0, data[24]); Assert.Equal(0x5a, data[25]);
    }

    private static Dictionary<string, byte[]> RunDosOutput(Cpu80386 cpu, Bus bus)
    {
        Dictionary<string, List<byte>> files = [];
        Dictionary<ushort, string> handles = [];
        for (int i = 0; i < 1000; i++)
        {
            uint pc = cpu.ProgramCounter;
            if (bus.Read(pc) != 0xcd || bus.Read(pc + 1) != 0x21) { cpu.Step(); continue; }
            uint function = (cpu.State.EAX >> 8) & 255;
            uint address = ((uint)cpu.State.DS << 4) + (ushort)cpu.State.EDX;
            ushort handle = (ushort)cpu.State.EBX;
            switch (function)
            {
                case 0x3c:
                    List<byte> name = [];
                    for (int n = 0; n < 32 && bus.Read(address + (uint)n) != 0; n++) name.Add(bus.Read(address + (uint)n));
                    string filename = System.Text.Encoding.ASCII.GetString(name.ToArray());
                    files.Add(filename, []);
                    handle = (ushort)(5 + handles.Count);
                    handles.Add(handle, filename);
                    cpu.SetRegister("AX", handle);
                    break;
                case 0x40:
                    int count = (ushort)cpu.State.ECX;
                    for (int n = 0; n < count; n++) files[handles[handle]].Add(bus.Read(address + (uint)n));
                    cpu.SetRegister("AX", count);
                    break;
                case 0x3e:
                    Assert.True(handles.Remove(handle));
                    cpu.SetRegister("AX", 0);
                    break;
                case 0x4c:
                    Assert.Equal(0u, cpu.State.EAX & 255);
                    Assert.Empty(handles);
                    return files.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
                default: throw new InvalidDataException($"Unexpected DOS function {function:X2}.");
            }
            cpu.SetRegister("EFLAGS", cpu.GetRegister("EFLAGS") & ~1L);
            cpu.SetRegister("EIP", cpu.State.EIP + 2);
        }
        throw new InvalidDataException("DOS output did not terminate.");
    }

    private static uint Read32(Bus bus, uint address) => (uint)(bus.Read(address) | bus.Read(address + 1) << 8
        | bus.Read(address + 2) << 16 | bus.Read(address + 3) << 24);

    private static void Replay(byte[] data)
    {
        ValidateCaptureLayout(data);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6));
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> record = data.AsSpan(8 + i * 32, 32);
            uint Word(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8 + i * 32 + offset));
            Check(record[0], Word(4), Word(8), Word(12), Word(16), Word(20), Word(24), Word(28));
        }
    }

    private static void ValidateCaptureLayout(byte[] data)
    {
        Assert.True(data.Length >= 8 && data.AsSpan(0, 6).SequenceEqual("I486V1"u8));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6));
        Assert.Equal(8 + count * 32, data.Length);
        Assert.True(count > 0);
        byte[] operations = data[8] switch
        {
            0 => [0, 1, 2, 3, 4],
            5 => [5, 6, 7, 8],
            9 => [9, 10, 11, 12],
            13 => [13, 14, 15, 16, 17],
            18 => [18, 19, 20, 21, 22],
            23 => [23, 24, 25, 26, 27, 28],
            _ => throw new InvalidDataException("Unknown 486 capture width.")
        };
        Assert.Equal(operations.Length * Inputs.Length * Inputs.Length * 2, count);
        int index = 0;
        foreach (byte operation in operations)
        foreach (uint eax in Inputs)
        foreach (uint ebx in Inputs)
        foreach (uint ecx in MemoryInputs)
        {
            ReadOnlySpan<byte> record = data.AsSpan(8 + index++ * 32, 32);
            Assert.Equal(operation, record[0]);
            Assert.Equal(eax, BinaryPrimitives.ReadUInt32LittleEndian(record[4..]));
            Assert.Equal(ebx, BinaryPrimitives.ReadUInt32LittleEndian(record[8..]));
            Assert.Equal(ecx, BinaryPrimitives.ReadUInt32LittleEndian(record[12..]));
        }
    }

    private static void Check(int operation, uint eax, uint ebx, uint ecx,
        uint expectedEax, uint expectedEbx, uint expectedEcx, uint flags)
    {
        byte[] instruction = operation switch
        {
            0 => [0x66, 0x0F, 0xC8],
            1 => [0x66, 0x0F, 0xC1, 0xD8],
            2 => [0x66, 0x0F, 0xB1, 0xCB],
            3 => [0x66, 0x0F, 0xC1, 0x1E, 0x00, 0x02],
            4 => [0x66, 0x0F, 0xB1, 0x1E, 0x00, 0x02],
            5 => [0x0F, 0xC1, 0xD8],
            6 => [0x0F, 0xB1, 0xCB],
            7 => [0x0F, 0xC1, 0x1E, 0x00, 0x02],
            8 => [0x0F, 0xB1, 0x1E, 0x00, 0x02],
            9 => [0x0F, 0xC0, 0xD8],
            10 => [0x0F, 0xB0, 0xCB],
            11 => [0x0F, 0xC0, 0x1E, 0x00, 0x02],
            12 => [0x0F, 0xB0, 0x1E, 0x00, 0x02],
            13 => [0x66, 0x0F, 0xC1, 0xC0],
            14 => [0x66, 0x0F, 0xC1, 0xC3],
            15 => [0x66, 0x0F, 0xB1, 0xD8],
            16 => [0x66, 0x0F, 0xB1, 0xC3],
            17 => [0x66, 0x0F, 0xB1, 0xC0],
            18 => [0x0F, 0xC1, 0xC0],
            19 => [0x0F, 0xC1, 0xC3],
            20 => [0x0F, 0xB1, 0xD8],
            21 => [0x0F, 0xB1, 0xC3],
            22 => [0x0F, 0xB1, 0xC0],
            23 => [0x0F, 0xC0, 0xE0],
            24 => [0x0F, 0xC0, 0xC4],
            25 => [0x0F, 0xC0, 0xC0],
            26 => [0x0F, 0xB0, 0xC4],
            27 => [0x0F, 0xB0, 0xE0],
            28 => [0x0F, 0xB0, 0xE4],
            _ => throw new InvalidDataException($"Unknown 486 operation {operation}.")
        };
        Bus bus = new();
        for (int i = 0; i < instruction.Length; i++) bus.Write(0x100u + (uint)i, instruction[i]);
        Cpu80386 cpu = new(bus, new Ports(), Cpu80386Model.I80486DX);
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("EIP", 0x100);
        cpu.SetRegister("EAX", eax); cpu.SetRegister("EBX", ebx); cpu.SetRegister("ECX", ecx);
        for (int i = 0; i < 4; i++) bus.Write(0x200u + (uint)i, (byte)(ecx >> (i * 8)));
        cpu.SetRegister("EFLAGS", 0x202);
        cpu.Step();
        Assert.Null(cpu.LastFaultVector);
        Assert.Equal(expectedEax, cpu.GetRegister("EAX"));
        Assert.Equal(expectedEbx, cpu.GetRegister("EBX"));
        uint result = operation is 3 or 4 or 7 or 8 or 11 or 12
            ? (uint)(bus.Read(0x200) | bus.Read(0x201) << 8 | bus.Read(0x202) << 16 | bus.Read(0x203) << 24)
            : (uint)cpu.GetRegister("ECX");
        Assert.Equal(expectedEcx, result);
        Assert.Equal(flags & 0x8D5, cpu.GetRegister("EFLAGS") & 0x8D5);
    }

    private sealed class Bus : IBus
    {
        private readonly byte[] _memory = new byte[0x100000];
        public byte Read(uint address) => _memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFFF] = value;
    }

    private sealed class Ports : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
