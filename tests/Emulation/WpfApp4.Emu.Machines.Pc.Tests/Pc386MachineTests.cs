using System.Diagnostics;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Generic PC 386 (T16 stage 2): the 80386 on the AT bus, memory above 1 MiB, A20 (8042 and port 92h), CMOS, optional 387.</summary>
public sealed class Pc386MachineTests(ITestOutputHelper output)
{
    private static readonly MachineProfile Profile = new(Pc386Machine.ProfileName, "80386", Pc386Machine.ClockHz, [], [], []);

    private static BuiltMachine Build(Pc386Hardware? hardware = null, ReadOnlyMemory<byte>? bios = null) =>
        Pc386Machine.Create(Profile, bios, (hardware ?? Pc386Hardware.Default) with { CmosDirectory = AtTestSupport.TempCmosDirectory() });

    [Fact]
    public void Create_ShouldBuildAnAtBusWith80386()
    {
        var built = Build();

        Assert.IsType<AtBus>(built.Machine.Bus);
        Assert.IsType<Cpu80386>(built.Machine.Cpu);
        Assert.Equal(Pc386Machine.ClockHz, built.Machine.Timing.CpuClockHz);
        Assert.Equal(16 * 1024 * 1024, ((AtBus)built.Machine.Bus).RamBytes);
        Assert.Contains("hdc", built.Devices.Keys);
        Assert.DoesNotContain("com1", built.Devices.Keys);
    }

    [Fact]
    public void Create_ShouldRejectAnotherCpu()
    {
        Assert.Throws<ProfileException>(() => Pc386Machine.Create(new MachineProfile("x", "80286", 6_000_000, [], [], []), null, null, null));
        Assert.Throws<ProfileException>(() => Pc386Machine.Create(new MachineProfile("x", "80386", 0, [], [], []), null, null, null));
    }

    [Fact]
    public void Memory_ShouldBeUsableAbove1MiBAndAbove16MiB_WhenA20IsOpen()
    {
        var built = Build(new Pc386Hardware(RamBytes: 32 * 1024 * 1024));
        var bus = (AtBus)built.Machine.Bus;

        bus.Out(0x92, 0x02);
        bus.Write(0x0010_0000, 0x11);
        bus.Write(0x0100_0000, 0x22);
        bus.Write(0x01FF_FFFF, 0x33);

        Assert.Equal(0x11, bus.Read(0x0010_0000));
        Assert.Equal(0x22, bus.Read(0x0100_0000));
        Assert.Equal(0x33, bus.Read(0x01FF_FFFF));
        Assert.Equal(0xFF, bus.Read(0x0200_0000)); // past the installed RAM
    }

    [Fact]
    public void A20_ShouldFoldMegabyteBitWhenClosed_AndPort92OpensIt()
    {
        var bus = (AtBus)Build().Machine.Bus;
        bus.Write(0x0000_0010, 0x5A);
        bus.Write(0x0010_0010, 0xA5); // A20 closed: lands on 0x10

        Assert.Equal(0xA5, bus.Read(0x0000_0010));
        bus.Out(0x92, 0x02);
        Assert.Equal(0x00, bus.Read(0x0010_0010));
        Assert.Equal(0x02, bus.In(0x92));
    }

    [Fact]
    public void Cmos_ShouldReportInstalledMemoryAndCoprocessor()
    {
        var plain = (AtBus)Build(new Pc386Hardware(RamBytes: 8 * 1024 * 1024)).Machine.Bus;
        plain.Out(0x70, 0x17);
        var low = plain.In(0x71);
        plain.Out(0x70, 0x18);
        Assert.Equal(7 * 1024, low | (plain.In(0x71) << 8)); // extended memory KB
        plain.Out(0x70, 0x14);
        Assert.Equal(0, plain.In(0x71) & 0x02);

        var withFpu = (AtBus)Build(new Pc386Hardware(Coprocessor: true)).Machine.Bus;
        withFpu.Out(0x70, 0x14);
        Assert.Equal(0x02, withFpu.In(0x71) & 0x02);
    }

    [Fact]
    public void Coprocessor_ShouldBeOffByDefault_AndSetEtWhenFitted()
    {
        var cpu = (Cpu80386)Build().Machine.Cpu;
        Assert.Equal(0L, cpu.GetRegister("CR0") & 0x10);

        var withFpu = (Cpu80386)Build(new Pc386Hardware(Coprocessor: true)).Machine.Cpu;
        Assert.Equal(0x10L, withFpu.GetRegister("CR0") & 0x10);
    }

    [Fact]
    public void Port92HotReset_ShouldResetTheCpu()
    {
        var built = Build();
        var cpu = (Cpu80386)built.Machine.Cpu;
        var bus = (AtBus)built.Machine.Bus;
        cpu.SetRegister("EAX", 0x1234);

        bus.Out(0x92, 0x01);

        Assert.Equal(0, cpu.GetRegister("EAX"));
    }

    [Fact]
    public void TestBios_ShouldHaltInRealMode()
    {
        var built = Build();
        built.Machine.Reset();
        built.Machine.Run(10_000, CancellationToken.None);
        Assert.True(((Cpu80386)built.Machine.Cpu).Halted);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Run_ShouldNotAllocate_AndReportSpeed()
    {
        var bios = Pc386Machine.CreateTestBios();
        bios[0] = 0xEB; bios[1] = 0xFE; // JMP $: devices advance every batch
        var built = Build(bios: bios);
        built.Machine.Reset();
        built.Machine.Run(200_000, CancellationToken.None);

        var best = double.MaxValue;
        var bytes = long.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            built.Machine.Run(20_000_000, CancellationToken.None);
            watch.Stop();
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
        }

        output.WriteLine($"Pc386 Run 20 M cycles (JMP $ loop): best of 5 = {best:F1} ms, allocations {bytes} B");
        Assert.True(bytes < 4096, $"Run allocated {bytes} B");
    }

    [Fact]
    public void CdRom_ShouldAnswerOnTheSecondaryChannel_OnlyWhenFitted()
    {
        var without = Assert.IsType<AtBus>(Pc386Machine.Create(Profile, hardware: Pc386Hardware.Default with { CmosDirectory = AtTestSupport.TempCmosDirectory() }).Machine.Bus);
        Assert.Null(without.CdController);
        Assert.Equal(0xFF, without.In(0x177)); // nothing there, as before

        var bus = Assert.IsType<AtBus>(Pc386Machine.Create(Profile, hardware: Pc386Hardware.Default with { CdRom = true, CmosDirectory = AtTestSupport.TempCmosDirectory() }).Machine.Bus);
        Assert.NotNull(bus.CdController);
        Assert.Equal(0x14, bus.In(0x174)); // the ATAPI signature on the secondary channel
        Assert.Equal(0xEB, bus.In(0x175));
    }

    [Fact]
    public void CdRom_IdentifyPacketDevice_ShouldWorkThroughTheBusWithWordAccessAndRaiseIrq15()
    {
        var bus = Assert.IsType<AtBus>(Pc386Machine.Create(Profile, hardware: Pc386Hardware.Default with { CdRom = true, CmosDirectory = AtTestSupport.TempCmosDirectory() }).Machine.Bus);
        bus.Out(0x176, 0xA0);
        bus.Out(0x177, 0xA1); // IDENTIFY PACKET DEVICE
        Assert.NotEqual(0, bus.In(0x177) & 0x08);
        Assert.Equal(0x8580, bus.InWord(0x170));
        Assert.NotEqual(0, bus.InterruptController.Slave.RequestRegister & 0x80); // IRQ 15 = slave line 7

        bus.Out(0x376, 0x04); // SRST
        Assert.Equal(0x80, bus.In(0x376));
    }

    [Fact]
    public void Com2_WithCom1SerialMouse_RegistersSerialLineOnCom2_AndFiresIrq3Independently()
    {
        var built = Build(Pc386Hardware.Default with
        {
            Com1 = true,
            SerialMouse = true,
            Com2 = true,
            Com2Jumpers = new PcPortConfig(0x2F8, 3),
        });
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);

        Assert.True(built.Devices.ContainsKey("com1"));
        Assert.True(built.Devices.ContainsKey("com2"));
        Assert.True(built.Devices.ContainsKey("serial-mouse"));
        Assert.Same(built.Devices["com2"], built.Devices["serial-line"]);
        Assert.NotNull(bus.Com1);
        Assert.NotNull(bus.Com2);

        // Scratchpad registers on COM1 (3FFh) and COM2 (2FFh) remain independent.
        bus.Out(0x3FF, 0x3A);
        bus.Out(0x2FF, 0x7C);
        Assert.Equal(0x3A, bus.In(0x3FF));
        Assert.Equal(0x7C, bus.In(0x2FF));

        // Enable OUT2 (MCR bit 3) + THRE interrupt (IER bit 1) on COM2 and verify IRQ 3.
        bus.Out(0x2FC, 0x08);
        bus.Out(0x2F9, 0x02);
        Assert.NotEqual(0, bus.InterruptController.Master.RequestRegister & (1 << 3));
        Assert.Equal(0, bus.InterruptController.Master.RequestRegister & (1 << 4));
    }
}
