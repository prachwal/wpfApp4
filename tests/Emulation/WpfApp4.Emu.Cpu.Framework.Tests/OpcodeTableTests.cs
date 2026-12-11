namespace WpfApp4.Emu.Cpu.Framework.Tests;

public sealed unsafe class OpcodeTableTests
{
    /// <summary>Wariant podmienia jeden wpis: INC A dodaje 2.</summary>
    private sealed class DoubleIncCpu : TestCpu
    {
        public DoubleIncCpu(WpfApp4.Emu.Abstractions.IBus bus) : base(bus) { }

        protected override void Configure(OpcodeTable<TestCpu> table)
        {
            base.Configure(table);
            table.Set(0x3C, &IncByTwo, 4);
        }

        private static int IncByTwo(TestCpu cpu)
        {
            cpu.A += 2;
            return 0;
        }
    }

    private static int Dummy(TestCpu cpu) => 0;

    [Fact]
    public void Handler_Registered_For_Opcode_Is_Called_And_Cycles_Counted()
    {
        var bus = new TestBus();
        bus.Memory[0] = 0x0F; // ADD A,10: 5 cykli bazowych + 2 dodatkowe
        var cpu = new TestCpu(bus);

        var result = cpu.Step();

        Assert.Equal(10, cpu.A);
        Assert.Equal(7, result.Cycles);
        Assert.Equal(7, cpu.TotalCycles);
    }

    [Theory]
    [InlineData(0x01)]
    [InlineData(0x02)]
    public void Handler_Can_Read_CurrentOpcode_To_Serve_An_Opcode_Group(byte opcode)
    {
        var bus = new TestBus();
        bus.Memory[0] = opcode;
        var cpu = new TestCpu(bus);

        cpu.Step();

        Assert.Equal(opcode, cpu.SeenOpcode);
    }

    [Fact]
    public void Unknown_Opcode_Uses_OnUnknownOpcode_Default_4_Cycles()
    {
        var bus = new TestBus();
        bus.Memory[0] = 0xFF; // bez wpisu w tabeli
        var cpu = new TestCpu(bus);

        var result = cpu.Step();

        Assert.Equal(4, result.Cycles);
        Assert.Equal(1u, cpu.ProgramCounter);
        Assert.Equal(0, cpu.A);
        Assert.False(cpu.Halted);
    }

    [Fact]
    public void Subclass_Overrides_Single_Entry_Without_Affecting_Parent_Type()
    {
        var variantBus = new TestBus();
        var parentBus = new TestBus();
        variantBus.Memory[0] = 0x3C;
        parentBus.Memory[0] = 0x3C;
        parentBus.Memory[1] = 0x0F;
        variantBus.Memory[1] = 0x0F;

        // Wariant powstaje pierwszy, żeby sprawdzić, że jego tabela nie trafia do typu bazowego.
        var variant = new DoubleIncCpu(variantBus);
        var parent = new TestCpu(parentBus);
        variant.Step();
        parent.Step();
        variant.Step();
        parent.Step();

        Assert.Equal(2 + 10, variant.A); // INC podmieniony, ADD A,10 odziedziczony
        Assert.Equal(1 + 10, parent.A);
    }

    [Fact]
    public void Set_After_Seal_Throws_InvalidOperationException()
    {
        var table = new OpcodeTable<TestCpu>(256);
        table.Set(0x00, &Dummy, 4);
        table.Seal();

        Assert.Throws<InvalidOperationException>(() => table.Set(0x01, &Dummy, 4));

        // Configure wywołane po konstruktorze trafia na tabelę zapieczętowaną.
        var cpu = new TestCpu(new TestBus());
        Assert.Throws<InvalidOperationException>(() => cpu.ConfigureAgain());
    }

    [Fact]
    public void Two_Instances_Of_Same_Type_Do_Not_Share_Registers()
    {
        var busA = new TestBus();
        var busB = new TestBus();
        busA.Memory[0] = 0x3C;
        var first = new TestCpu(busA);
        var second = new TestCpu(busB);

        first.Step();

        Assert.Equal(1, first.A);
        Assert.Equal(1u, first.ProgramCounter);
        Assert.Equal(0, second.A);
        Assert.Equal(0u, second.ProgramCounter);
        Assert.Equal(0, second.TotalCycles);
    }

    [Fact]
    public void Dispatch_Does_Not_Allocate()
    {
        var bus = new TestBus();
        for (var i = 0; i < bus.Memory.Length; i += 3)
        {
            bus.Memory[i] = 0x3C;
            if (i + 1 < bus.Memory.Length) bus.Memory[i + 1] = 0x0F;
            if (i + 2 < bus.Memory.Length) bus.Memory[i + 2] = 0xFF;
        }

        var cpu = new TestCpu(bus);
        for (var i = 0; i < 10_000; i++) cpu.Step();

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100_000; i++) cpu.Step();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(cpu.TotalCycles > 0);
        Assert.Equal(0, allocated);
    }
}
