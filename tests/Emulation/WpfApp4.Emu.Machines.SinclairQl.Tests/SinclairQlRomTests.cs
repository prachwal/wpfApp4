using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.SinclairQl;
using WpfApp4.Emu.Runtime;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.SinclairQl.Tests;

public sealed class SinclairQlRomTests(ITestOutputHelper output)
{
    [LocalQlRomFact("ql_js.rom")]
    public void JsRomSendsStartupBitsAndReadsF1ThroughItsIpcDriver()
    {
        string romPath = LocalQlRomFactAttribute.FindLocalRom("ql_js.rom")!;
        Cpu68000? cpu = null;
        Zx8302Peripheral peripheral = new(new Zx8301Video(), level => cpu?.SetInterruptLevel(level));
        TracingBus bus = new(new SinclairQlBus(File.ReadAllBytes(romPath), 128 * 1024, peripheral));
        cpu = new Cpu68000(bus);
        Machine machine = new(cpu, bus, [peripheral], new MachineTiming(SinclairQlProfile.CpuClockHz));
        machine.Reset();
        machine.Run(8 * SinclairQlProfile.CpuClockHz, CancellationToken.None);

        output.WriteLine($"PC=${cpu.ProgramCounter:X6}, cycles={machine.TotalCpuCycles}: {Convert.ToHexString(bus.Writes.ToArray())}");
        byte[] startup = [0x01, 0x0E, 0x0E, 0x0C, 0x0E, 0x0C, 0x0C, 0x0C, 0x0E]; // Set baud (D), parameter 1.
        Assert.Equal(startup, bus.Writes.Take(startup.Length));
        Assert.True(bus.FrameInterruptsClearedByRom >= 2, "QDOS must repeatedly read and clear the frame interrupt.");

        peripheral.Ipc.SetMatrixRow(0, 0x02); // F1.
        peripheral.Ipc.SetMatrixRow(0, 0);
        int framesBeforeF1 = bus.FrameInterruptsClearedByRom;
        machine.Run(2 * SinclairQlProfile.CpuClockHz, CancellationToken.None);
        Assert.Equal(0, peripheral.Ipc.PendingKeys);
        Assert.True(bus.FrameInterruptsClearedByRom > framesBeforeF1);

        peripheral.Ipc.SetMatrixRow(0, 0x02);
        peripheral.Ipc.SetMatrixRow(0, 0);
        bus.Writes.Clear();
        // Call the original ROM routine to test IPC independently of the QDOS interrupt dispatcher.
        int status = RunIpcDriver(machine, cpu, bus, 0xFFFFFFA1, 0xFBA);
        output.WriteLine($"IPC status return: ${status:X8}, writes: {Convert.ToHexString(bus.Writes.ToArray())}");
        Assert.Equal(1, (status >> 7) & 0xFF);

        int keyCount = RunIpcDriver(machine, cpu, bus, 0xFFFFFFC8, 0xFBC);
        int key = RunIpcDriver(machine, cpu, bus, 0xFFFFFFFA, 0xFBE);
        Assert.Equal(1, (keyCount >> 7) & 0x0F);
        Assert.Equal(0x39, (key >> 7) & 0xFFF);
        Assert.Equal(0, peripheral.Ipc.PendingKeys);
    }

    private static int RunIpcDriver(Machine machine, Cpu68000 cpu, TracingBus bus, uint d1, uint romEntry)
    {
        const uint stack = 0x30000;
        const uint returnPc = 0x31000;
        cpu.SetRegister("SR", 0x2700);
        cpu.SetRegister("SP", stack);
        bus.WriteWordBigEndian(stack, (ushort)(returnPc >> 16), M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(stack + 2, unchecked((ushort)returnPc), M68kFunctionCode.SupervisorData);
        cpu.SetRegister("D1", d1);
        cpu.SetRegister("PC", romEntry);
        for (int step = 0; step < 1_000 && cpu.ProgramCounter != returnPc; step++) machine.RunInstruction();
        Assert.Equal(returnPc, cpu.ProgramCounter);
        return unchecked((int)cpu.GetRegister("D1"));
    }

    private sealed class TracingBus(SinclairQlBus bus) : IM68kBus
    {
        public List<byte> Writes { get; } = [];
        public int FrameInterruptsClearedByRom { get; private set; }
        private bool _insideLevel2Interrupt;
        private bool _frameSeenByRom;
        public byte Read(uint address) => ReadByte(address, M68kFunctionCode.UserData);
        public void Write(uint address, byte value) => WriteByte(address, value, M68kFunctionCode.UserData);
        public byte ReadByte(uint address, M68kFunctionCode functionCode)
        {
            byte value = bus.ReadByte(address, functionCode);
            if (_insideLevel2Interrupt && (address & SinclairQlBus.AddressMask) == 0x18021 && (value & 0x08) != 0)
                _frameSeenByRom = true;
            return value;
        }
        public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
        {
            address &= SinclairQlBus.AddressMask;
            if (address == 0x18003 && Writes.Count < 128) Writes.Add(value);
            if (address == 0x18021 && (value & 0x08) != 0 && _frameSeenByRom)
            {
                FrameInterruptsClearedByRom++;
                _frameSeenByRom = false;
                _insideLevel2Interrupt = false;
            }
            bus.WriteByte(address, value, functionCode);
        }

        public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode) =>
            (ushort)((ReadByte(address, functionCode) << 8) | ReadByte(address + 1, functionCode));

        public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
        {
            WriteByte(address, (byte)(value >> 8), functionCode);
            WriteByte(address + 1, (byte)value, functionCode);
        }

        public byte AcknowledgeInterrupt(int level)
        {
            _insideLevel2Interrupt = level == 2;
            _frameSeenByRom = false;
            return bus.AcknowledgeInterrupt(level);
        }
    }
}
