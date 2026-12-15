using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Model-specific memory, timer and interrupt behaviour of the AC variants.</summary>
public sealed class CpuVariantTests
{
    [Theory]
    [InlineData(false, false, CpuMode.RunRomRam)]
    [InlineData(false, true, CpuMode.Reset)]
    [InlineData(true, false, CpuMode.Pause)]
    [InlineData(true, true, CpuMode.RunRamOnly)]
    public void Cdp1804Ac_mode_table_uses_both_run_variants(bool clearHigh, bool waitHigh, CpuMode expected)
    {
        var pins = new LinePins { ClearHigh = clearHigh, WaitHigh = waitHigh };

        Assert.Equal(expected, CpuVariant.Cdp1804Ac.ResolveMode(pins));
    }

    [Theory]
    [InlineData(CpuVariantKind.Cdp1805Ac)]
    [InlineData(CpuVariantKind.Cdp1806Ac)]
    public void Ac_variants_reject_clear_wait_zero(CpuVariantKind kind)
    {
        var variant = kind == CpuVariantKind.Cdp1805Ac ? CpuVariant.Cdp1805Ac : CpuVariant.Cdp1806Ac;
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };

        Assert.Throws<InvalidOperationException>(() => variant.ResolveMode(pins));
    }

    [Fact]
    public void Run_mode_helper_covers_all_run_variants()
    {
        Assert.True(CpuModeResolver.IsRunMode(CpuMode.Run));
        Assert.True(CpuModeResolver.IsRunMode(CpuMode.RunRomRam));
        Assert.True(CpuModeResolver.IsRunMode(CpuMode.RunRamOnly));
        Assert.False(CpuModeResolver.IsRunMode(CpuMode.Pause));
    }

    [Fact]
    public void Direct_construction_rejects_an_incomplete_1804Ac_rom()
    {
        Assert.Throws<ArgumentException>(() => new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), variant: CpuVariant.Cdp1804Ac));
    }

    [Fact]
    public void Variants_expose_their_exact_models_and_require_the_extended_registry()
    {
        var cpu = Build1805(NopMemory(), new LinePins());

        Assert.Equal("CDP1805AC", cpu.Model);
        Assert.Equal("CDP1805AC", cpu.Snapshot().Model);
        Assert.Equal(Cdp1804ExtendedRegistry.CreateFull().Signature, cpu.Snapshot().RegistrySignature);
        Assert.NotNull(cpu.VariantMemory);
        Assert.Equal(64, cpu.VariantMemory.Ram.Length);
    }

    [Fact]
    public void Cdp1804Ac_runs_from_internal_rom_and_writes_internal_ram()
    {
        var rom = new byte[2048];
        rom[0] = 0xF8;
        rom[1] = 0x42;
        rom[2] = 0x51;
        rom[3] = 0x00;
        var external = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        var cpu = CpuBuilder.Cdp1804Ac()
            .WithBus(external)
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRom(rom)
            .WithInternalRam(0x0200)
            .WithPins(pins)
            .WithInitialState(state => state.Registers[1] = 0x0200)
            .Build();

        cpu.Run(200);

        Assert.Equal((byte)0x42, cpu.State.D);
        Assert.Equal((byte)0x42, cpu.VariantMemory!.Ram.Span[0]);
        Assert.Equal((byte)0, external.Read(0x0200));
        Assert.Equal((byte)0x42, cpu.Snapshot().InternalRam.Span[0]);
    }

    [Fact]
    public void Cdp1804Ac_ram_only_mode_fetches_external_memory_and_selects_ram_with_me()
    {
        var rom = new byte[2048];
        rom[0] = 0x68;
        var external = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        external.Write(0, 0xF8);
        external.Write(1, 0x5A);
        external.Write(2, 0x51);
        external.Write(3, 0x00);
        var pins = new LinePins { ClearHigh = true, WaitHigh = true, MemoryEnable = true };
        var cpu = CpuBuilder.Cdp1804Ac()
            .WithBus(external)
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRom(rom)
            .WithInternalRam(0x0200)
            .WithPins(pins)
            .WithInitialState(state => state.Registers[1] = 0x0200)
            .Build();

        cpu.Run(200);

        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.Equal((byte)0x5A, cpu.VariantMemory!.Ram.Span[0]);
        Assert.Equal((byte)0, external.Read(0x0200));
    }

    [Fact]
    public void Cdp1805Ac_uses_me_to_select_its_ram()
    {
        var external = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        external.Write(0, 0xF8);
        external.Write(1, 0x33);
        external.Write(2, 0x51);
        external.Write(3, 0x00);
        var pins = new LinePins { MemoryEnable = true };
        var cpu = Build1805(external, pins, ramStart: 0x0200);
        cpu.State.Registers[1] = 0x0200;

        cpu.Run(200);

        Assert.Equal((byte)0x33, cpu.VariantMemory!.Ram.Span[0]);
        Assert.Equal((byte)0, external.Read(0x0200));
    }

    [Fact]
    public void Cdp1805Ac_exposes_external_memory_when_me_is_inactive()
    {
        var external = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        external.Write(0, 0xF8);
        external.Write(1, 0x44);
        external.Write(2, 0x51);
        external.Write(3, 0x00);
        var pins = new LinePins { MemoryEnable = false };
        var cpu = Build1805(external, pins, ramStart: 0x0200);
        cpu.State.Registers[1] = 0x0200;

        cpu.Run(200);

        Assert.Equal((byte)0x44, external.Read(0x0200));
        Assert.Equal((byte)0, cpu.VariantMemory!.Ram.Span[0]);
    }

    [Fact]
    public void Cdp1806Ac_has_no_internal_memory()
    {
        var external = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        external.Write(0, 0xF8);
        external.Write(1, 0x55);
        external.Write(2, 0x51);
        external.Write(3, 0x00);
        var cpu = CpuBuilder.Cdp1806Ac()
            .WithBus(external)
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInitialState(state => state.Registers[1] = 0x0200)
            .Build();

        cpu.Run(200);

        Assert.Equal((byte)0x55, external.Read(0x0200));
        Assert.Null(cpu.VariantMemory);
        Assert.Empty(cpu.Snapshot().InternalRam.ToArray());
    }

    [Fact]
    public void Cdp1804Ac_honours_a_nonzero_rom_start()
    {
        var rom = new byte[2048];
        rom[0] = 0xF8;
        rom[1] = 0x77;
        rom[2] = 0x00;
        var external = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        external.Write(0, 0x00);
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        var cpu = CpuBuilder.Cdp1804Ac()
            .WithBus(external)
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRom(rom, 0x0800)
            .WithInternalRam(0x0200)
            .WithPins(pins)
            .Build();
        cpu.Step();
        cpu.State.Registers[0] = 0x0800;

        cpu.Run(100);

        Assert.Equal((byte)0x77, cpu.State.D);
    }

    [Fact]
    public void Variant_presets_require_io_and_dma()
    {
        var missingServices = CpuBuilder.Cdp1805Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithInternalRam(0x0200);
        var missingDma = CpuBuilder.Cdp1806Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus());

        Assert.Throws<InvalidOperationException>(() => missingServices.Build());
        Assert.Throws<InvalidOperationException>(() => missingDma.Build());
    }

    [Fact]
    public void Preset_validation_requires_rom_and_ram_start_for_1804Ac()
    {
        var missingRom = CpuBuilder.Cdp1804Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRam(0x0200);
        var missingRam = CpuBuilder.Cdp1804Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRom(new byte[2048]);

        Assert.Throws<InvalidOperationException>(() => missingRom.Build());
        Assert.Throws<InvalidOperationException>(() => missingRam.Build());
    }

    [Fact]
    public void Preset_validation_rejects_a_rom_on_a_model_without_rom()
    {
        var withRom = CpuBuilder.Cdp1806Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRom(new byte[2048]);
        var withRam = CpuBuilder.Cdp1806Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRam(0x0200);

        Assert.Throws<InvalidOperationException>(() => withRom.Build());
        Assert.Throws<InvalidOperationException>(() => withRam.Build());
    }

    [Fact]
    public void Internal_ram_read_covers_the_first_and_last_byte()
    {
        var external = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        external.Write(0, 0x41);
        external.Write(1, 0x00);
        var cpu = Build1805(external, new LinePins(), ramStart: 0x0200);
        var ram = new byte[64];
        ram[0] = 0x5A;
        ram[63] = 0xA5;
        cpu.VariantMemory!.LoadRam(ram);
        cpu.Step();
        cpu.State.Registers[1] = 0x0200;
        cpu.Step();
        cpu.Step();
        Assert.Equal((byte)0x5A, cpu.State.D);

        var last = Build1805(external, new LinePins(), ramStart: 0x0200);
        last.VariantMemory!.LoadRam(ram);
        last.Step();
        last.State.Registers[1] = 0x023F;
        last.Step();
        last.Step();
        Assert.Equal((byte)0xA5, last.State.D);
    }

    [Fact]
    public void Internal_ram_wins_over_rom_and_me_is_ignored_in_rom_ram_mode()
    {
        var rom = new byte[2048];
        rom[0] = 0x99;
        rom[0x0100] = 0x77;
        var pins = new LinePins { ClearHigh = false, WaitHigh = false, MemoryEnable = false };
        var cpu = CpuBuilder.Cdp1804Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRom(rom)
            .WithInternalRam(0)
            .WithPins(pins)
            .Build();

        Assert.Equal((byte)0, cpu.VariantMemory!.Read(0));
        cpu.VariantMemory.Write(0, 0x55);
        Assert.Equal((byte)0x55, cpu.VariantMemory.Read(0));
        Assert.Equal((byte)0x77, cpu.VariantMemory.Read(0x0100));
    }

    [Fact]
    public void Reset_preserves_internal_ram_and_counter_values()
    {
        var cpu = Build1805(NopMemory(), new LinePins());
        cpu.State.Counter = 0x12;
        cpu.State.CounterHolding = 0x34;
        cpu.State.CounterMode = CounterTimerMode.Timer;
        var ram = new byte[64];
        ram[0] = 0x66;
        cpu.VariantMemory!.LoadRam(ram);

        cpu.Reset();

        Assert.Equal((byte)0x12, cpu.State.Counter);
        Assert.Equal((byte)0x34, cpu.State.CounterHolding);
        Assert.Equal((byte)0x66, cpu.VariantMemory.Ram.Span[0]);
        Assert.Equal(CounterTimerMode.Stopped, cpu.State.CounterMode);
    }

    [Fact]
    public void Held_reset_preserves_counter_and_ram()
    {
        var pins = new LinePins { ClearHigh = false, WaitHigh = true };
        var cpu = Build1805(NopMemory(), pins);
        cpu.State.Counter = 0x12;
        cpu.State.CounterHolding = 0x34;
        var ram = new byte[64];
        ram[0] = 0x66;
        cpu.VariantMemory!.LoadRam(ram);

        var reset = cpu.Step();

        Assert.Equal(StepStatus.Reset, reset.Status);
        Assert.Equal((byte)0x12, cpu.State.Counter);
        Assert.Equal((byte)0x34, cpu.State.CounterHolding);
        Assert.Equal((byte)0x66, cpu.VariantMemory.Ram.Span[0]);
        Assert.Equal((byte)0, cpu.State.CounterPrescaler);
        Assert.False(cpu.State.CounterInterrupt);
        Assert.True(cpu.State.CounterInterruptEnable);
        Assert.True(cpu.State.ExternalInterruptEnable);
        Assert.False(cpu.State.ToggleQ);
    }

    [Fact]
    public void Internal_rom_and_ram_validation_rejects_wrong_sizes_and_alignment()
    {
        var wrongSize = CpuBuilder.Cdp1804Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRom(new byte[1024])
            .WithInternalRam(0x0200);
        var wrongRomStart = CpuBuilder.Cdp1804Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRom(new byte[2048], 0x0400)
            .WithInternalRam(0x0200);
        var wrongRamStart = CpuBuilder.Cdp1805Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRam(0x023F);

        Assert.Throws<ArgumentException>(() => wrongSize.Build());
        Assert.Throws<ArgumentOutOfRangeException>(() => wrongRomStart.Build());
        Assert.Throws<ArgumentOutOfRangeException>(() => wrongRamStart.Build());
    }

    [Fact]
    public void Timer_underflows_reloads_the_holding_register_and_toggles_q()
    {
        var sink = new CountingQOutput();
        var cpu = Build1805(NopMemory(), new LinePins(), qOutput: sink);
        cpu.Step();
        cpu.State.Counter = 1;
        cpu.State.CounterHolding = 1;
        cpu.State.CounterMode = CounterTimerMode.Timer;
        cpu.State.CounterPrescaler = 31;
        cpu.State.ToggleQ = true;
        cpu.State.Q = false;

        cpu.Step();
        cpu.Step();

        Assert.Equal((byte)1, cpu.State.Counter);
        Assert.True(cpu.State.CounterInterrupt);
        Assert.True(cpu.State.Q);
        Assert.Equal(1, sink.Count);
        Assert.True(sink.Last);
    }

    [Fact]
    public void Timer_decrements_every_thirty_two_cycles()
    {
        var cpu = Build1805(NopMemory(), new LinePins());
        cpu.Step();
        cpu.State.Counter = 5;
        cpu.State.CounterHolding = 5;
        cpu.State.CounterMode = CounterTimerMode.Timer;
        cpu.Step();
        cpu.State.CounterPrescaler = 0;

        for (var index = 0; index < 31; index++)
        {
            cpu.Step();
        }

        Assert.Equal((byte)5, cpu.State.Counter);

        cpu.Step();

        Assert.Equal((byte)4, cpu.State.Counter);
    }

    [Fact]
    public void Event_mode_counts_high_to_low_ef1_transitions()
    {
        var pins = new LinePins { Ef1 = true };
        var cpu = Build1805(NopMemory(), pins);
        cpu.Step();
        cpu.State.Counter = 2;
        cpu.State.CounterHolding = 1;
        cpu.State.CounterMode = CounterTimerMode.Event1;
        cpu.Step();
        pins.Ef1 = false;
        cpu.Step();

        Assert.Equal((byte)1, cpu.State.Counter);

        pins.Ef1 = true;
        cpu.Step();
        pins.Ef1 = false;
        cpu.Step();

        Assert.Equal((byte)1, cpu.State.Counter);
        Assert.True(cpu.State.CounterInterrupt);
    }

    [Fact]
    public void Pulse_width_mode_stops_on_the_gate_rising_edge()
    {
        var pins = new LinePins { Ef1 = false };
        var cpu = Build1805(NopMemory(), pins);
        cpu.Step();
        cpu.State.Counter = 2;
        cpu.State.CounterHolding = 1;
        cpu.State.CounterMode = CounterTimerMode.PulseWidth1;
        cpu.Step();
        cpu.Step();

        Assert.Equal((byte)1, cpu.State.Counter);

        pins.Ef1 = true;
        cpu.Step();

        Assert.Equal(CounterTimerMode.Stopped, cpu.State.CounterMode);
        Assert.True(cpu.State.CounterInterrupt);
        Assert.Equal((byte)1, cpu.State.Counter);
    }

    [Fact]
    public void Pulse_width_is_frozen_in_idle_but_a_gate_edge_still_stops_it()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { Ef1 = false };
        var cpu = Build1805(memory, pins);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        Assert.True(cpu.State.IsIdle);
        cpu.State.Counter = 5;
        cpu.State.CounterHolding = 5;
        cpu.State.CounterMode = CounterTimerMode.PulseWidth1;
        cpu.Step();
        cpu.Step();

        Assert.Equal((byte)5, cpu.State.Counter);

        pins.Ef1 = true;
        cpu.Step();

        Assert.Equal(CounterTimerMode.Stopped, cpu.State.CounterMode);
        Assert.True(cpu.State.CounterInterrupt);
    }

    [Fact]
    public void Event_mode_still_counts_while_paused()
    {
        var pins = new LinePins { WaitHigh = false, Ef1 = true };
        var cpu = Build1805(NopMemory(), pins);
        cpu.Step();
        cpu.State.Counter = 5;
        cpu.State.CounterHolding = 5;
        cpu.State.CounterMode = CounterTimerMode.Event1;
        cpu.Step();
        pins.Ef1 = false;
        cpu.Step();

        Assert.Equal((byte)4, cpu.State.Counter);
    }

    [Fact]
    public void Timer_and_pulse_are_frozen_while_paused()
    {
        var pins = new LinePins { WaitHigh = false, Ef1 = false };
        var cpu = Build1805(NopMemory(), pins);
        cpu.Step();
        cpu.State.Counter = 5;
        cpu.State.CounterHolding = 5;
        cpu.State.CounterMode = CounterTimerMode.Timer;
        cpu.State.CounterPrescaler = 31;
        cpu.Step();

        Assert.Equal((byte)5, cpu.State.Counter);

        cpu.State.CounterMode = CounterTimerMode.PulseWidth1;
        cpu.Step();

        Assert.Equal((byte)5, cpu.State.Counter);
    }

    [Fact]
    public void With_memory_validates_rom_and_ram_configuration()
    {
        Assert.Throws<ArgumentException>(() => CpuVariant.Cdp1804Ac.WithMemory(new byte[1024], 0, 0x0200));
        Assert.Throws<ArgumentOutOfRangeException>(() => CpuVariant.Cdp1804Ac.WithMemory(new byte[2048], 0x0400, 0x0200));
        Assert.Throws<ArgumentOutOfRangeException>(() => CpuVariant.Cdp1805Ac.WithMemory(ReadOnlySpan<byte>.Empty, 0, 0x023F));
    }

    [Fact]
    public void Pulse_width_underflow_sets_ci_and_continues_until_the_gate_rises()
    {
        var pins = new LinePins { Ef1 = false };
        var cpu = Build1805(NopMemory(), pins);
        cpu.Step();
        cpu.State.Counter = 1;
        cpu.State.CounterHolding = 1;
        cpu.State.CounterMode = CounterTimerMode.PulseWidth1;
        cpu.Step();
        cpu.Step();

        Assert.True(cpu.State.CounterInterrupt);
        Assert.Equal(CounterTimerMode.PulseWidth1, cpu.State.CounterMode);
        Assert.Equal((byte)1, cpu.State.Counter);

        pins.Ef1 = true;
        cpu.Step();

        Assert.Equal(CounterTimerMode.Stopped, cpu.State.CounterMode);
    }

    [Fact]
    public void Timer_is_frozen_in_idle_but_event_mode_still_counts()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { Ef1 = true };
        var cpu = Build1805(memory, pins);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        Assert.True(cpu.State.IsIdle);

        cpu.State.Counter = 2;
        cpu.State.CounterHolding = 2;
        cpu.State.CounterMode = CounterTimerMode.Timer;
        cpu.State.CounterPrescaler = 31;
        cpu.Step();
        cpu.Step();

        Assert.Equal((byte)2, cpu.State.Counter);

        cpu.State.CounterMode = CounterTimerMode.Event1;
        cpu.Step();
        pins.Ef1 = false;
        cpu.Step();

        Assert.Equal((byte)1, cpu.State.Counter);
    }

    [Fact]
    public void Counter_interrupt_enters_s3_when_cie_and_mie_are_set()
    {
        var cpu = Build1805(NopMemory(), new LinePins());
        cpu.Step();
        cpu.State.CounterInterrupt = true;
        cpu.State.CounterInterruptEnable = true;
        cpu.State.IE = true;
        cpu.Step();
        cpu.Step();
        var execute = cpu.Step();

        Assert.Equal(MachineCycle.S1, execute.Cycle);
        Assert.Equal(MachineCycle.S3, cpu.State.Cycle);
        var s3 = cpu.Step();
        Assert.Equal(MachineCycle.S3, s3.Cycle);
        Assert.Equal((byte)2, cpu.State.X);
        Assert.Equal((byte)1, cpu.State.P);
        Assert.False(cpu.State.IE);
    }

    [Fact]
    public void External_interrupt_is_gated_by_xie()
    {
        var pins = new LinePins { Interrupt = true };
        var cpu = Build1805(NopMemory(), pins);
        cpu.Step();
        cpu.State.ExternalInterruptEnable = false;
        cpu.State.IE = true;
        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);

        cpu.State.ExternalInterruptEnable = true;
        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.Equal(MachineCycle.S3, cpu.State.Cycle);
    }

    [Fact]
    public void Counter_interrupt_is_gated_by_cie()
    {
        var cpu = Build1805(NopMemory(), new LinePins());
        cpu.Step();
        cpu.State.CounterInterrupt = true;
        cpu.State.CounterInterruptEnable = false;
        cpu.State.IE = true;
        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);
    }

    private static CompiledMemoryMap NopMemory()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        for (var address = 0; address < 256; address++)
        {
            memory.Write((ushort)address, 0xC4);
        }

        return memory;
    }

    private static Cpu Build1805(
        CompiledMemoryMap memory,
        LinePins pins,
        ushort ramStart = 0x0200,
        IQOutput? qOutput = null)
    {
        var builder = CpuBuilder.Cdp1805Ac()
            .WithBus(memory)
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInternalRam(ramStart)
            .WithPins(pins);
        if (qOutput is not null)
        {
            builder.WithQOutput(qOutput);
        }

        return builder.Build();
    }

    private sealed class CountingQOutput : IQOutput
    {
        public int Count { get; private set; }

        public bool Last { get; private set; }

        public void OnQChanged(bool value)
        {
            Count++;
            Last = value;
        }
    }

    private sealed class StubIoBus : IPortBus
    {
        public byte In(ushort port) => 0;

        public void Out(ushort port, byte value)
        {
        }
    }

    private sealed class StubDmaBus : IDmaBus
    {
        public byte ReadInput() => 0;

        public void WriteOutput(byte value)
        {
        }
    }
}
