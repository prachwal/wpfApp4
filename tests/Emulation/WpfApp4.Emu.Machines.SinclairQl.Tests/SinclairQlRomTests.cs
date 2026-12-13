using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.SinclairQl;
using WpfApp4.Emu.Runtime;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.SinclairQl.Tests;

public sealed class SinclairQlRomTests(ITestOutputHelper output)
{
    // The local ql_js.rom slot holds Minerva 1.98. QDOS drives the IPC bit link on $18003/$18020
    // (M/ip/int.asm in the ROM sources) and clears the frame request in its level-2 handler.
    [LocalQlRomFact("ql_js.rom")]
    public void RomSendsStartupIpcBitsAndDrainsTheF1Record()
    {
        QlRomHarness harness = QlRomHarness.Create();
        harness.Run(Cycles(8));

        output.WriteLine($"PC=${harness.Cpu.ProgramCounter:X6}, cycles={harness.Machine.TotalCpuCycles}: " +
                         $"{Convert.ToHexString(harness.Bus.Writes.ToArray())}");
        byte[] startup = [0x01, 0x0E, 0x0E, 0x0C, 0x0E, 0x0C, 0x0C, 0x0C, 0x0E]; // Set baud (command D), parameter 1.
        Assert.Equal(startup, harness.Bus.Writes.Take(startup.Length));
        Assert.True(harness.Bus.FrameInterruptsClearedByRom >= 2, "QDOS must repeatedly read and clear the frame interrupt.");

        // F1 arrives as a KEYROW contact; the ROM's own frame poll has to read it through IPC command 8.
        harness.Peripheral.Ipc.SetMatrixRow(0, 0x02);
        harness.Peripheral.Ipc.SetMatrixRow(0, 0);
        int framesBeforeF1 = harness.Bus.FrameInterruptsClearedByRom;
        harness.Run(Cycles(6)); // past the ~10 s boot prompt timeout: a missed F1 would fall back to TV mode
        Assert.Equal(0, harness.Peripheral.Ipc.PendingKeys);
        Assert.True(harness.Bus.FrameInterruptsClearedByRom > framesBeforeF1);
        // F1 during the boot prompt selects the monitor screen (MC_STAT bit 3 clear), see sb/start.asm read_key.
        Assert.Equal(0, harness.Peripheral.VideoMode & 0x08);
    }

    // Without a key the bootstrap waits for ~10 s (sb/start.asm read_key) and then falls back to the TV mode
    // of the restart flags: 8 colours and the tv_def windows (blue 448x200 console, black 448x40 command strip).
    [LocalQlRomFact("ql_js.rom")]
    public void BootPromptTimeoutSelectsTvModeAndTheTvWindowLayout()
    {
        QlRomHarness harness = QlRomHarness.Create();
        harness.Run(Cycles(14));

        output.WriteLine($"video mode=${harness.Peripheral.VideoMode:X2}, PC=${harness.Cpu.ProgramCounter:X6}, " +
                         $"frame interrupts={harness.Bus.FrameInterruptsClearedByRom}");
        Assert.Equal(0x08, harness.Peripheral.VideoMode & 0x08);
        Assert.True(harness.Bus.FrameInterruptsClearedByRom >= 500, "QDOS keeps handling frame interrupts after the boot.");

        uint[] pixels = new uint[Zx8301Video.Width * Zx8301Video.Height];
        harness.Video.Render(harness.BusMemory.Memory, harness.Peripheral.VideoMode, pixels);
        Assert.Equal(0xFF0000FFu, pixels[(16 * Zx8301Video.Width) + 32]);  // Blue paper of windows #1/#2 at (32,16).
        Assert.Equal(0xFF000000u, pixels[(216 * Zx8301Video.Width) + 200]); // Black command strip, tv_def #0 at y_0 = 216.
        Assert.NotEqual(0xFF000000u, pixels[(216 * Zx8301Video.Width) + 32]); // SuperBASIC cursor at the strip's origin.
    }

    private static long Cycles(int seconds) => seconds * SinclairQlProfile.CpuClockHz;

    private sealed class QlRomHarness
    {
        private QlRomHarness(Cpu68000 cpu, TracingBus bus, Zx8301Video video, Zx8302Peripheral peripheral, Machine machine, SinclairQlBus memory)
        {
            Cpu = cpu; Bus = bus; Video = video; Peripheral = peripheral; Machine = machine; BusMemory = memory;
        }

        public Cpu68000 Cpu { get; }
        public TracingBus Bus { get; }
        public Zx8301Video Video { get; }
        public Zx8302Peripheral Peripheral { get; }
        public Machine Machine { get; }
        public SinclairQlBus BusMemory { get; }

        public static QlRomHarness Create()
        {
            string romPath = LocalQlRomFactAttribute.FindLocalRom("ql_js.rom")!;
            Zx8301Video video = new();
            Cpu68000? cpu = null;
            Zx8302Peripheral peripheral = new(video, level => cpu?.SetInterruptLevel(level));
            SinclairQlBus memory = new(File.ReadAllBytes(romPath), 128 * 1024, peripheral);
            TracingBus bus = new(memory);
            cpu = new Cpu68000(bus);
            Machine machine = new(cpu, bus, [peripheral], new MachineTiming(SinclairQlProfile.CpuClockHz));
            machine.Reset();
            return new QlRomHarness(cpu, bus, video, peripheral, machine, memory);
        }

        public void Run(long cycles) => Machine.Run(cycles, CancellationToken.None);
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
