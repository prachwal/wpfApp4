using System.Security.Cryptography;
using WpfApp4.Emu.Cpu.Cdp1802;
using CpuSnapshot = WpfApp4.Emu.Cpu.Cdp1802.CpuSnapshot;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Internal memory and variant state through snapshots.</summary>
public sealed class ExtendedSnapshotTests
{
    [Fact]
    public void Snapshot_contains_internal_ram_and_the_rom_fingerprint()
    {
        var rom = new byte[2048];
        rom[0] = 0x11;
        rom[1] = 0x22;
        var cpu = Build1804(rom);
        var ram = new byte[64];
        ram[0] = 0x5A;
        cpu.VariantMemory!.LoadRam(ram);

        var snapshot = cpu.Snapshot();

        Assert.Equal("CDP1804AC", snapshot.Model);
        Assert.Equal(64, snapshot.InternalRam.Length);
        Assert.Equal((byte)0x5A, snapshot.InternalRam.Span[0]);
        Assert.Equal(ExpectedFingerprint(rom), snapshot.InternalRomFingerprint);
    }

    [Fact]
    public void Restore_returns_internal_ram_to_the_snapshot_contents()
    {
        var rom = new byte[2048];
        var cpu = Build1804(rom);
        var original = new byte[64];
        original[0] = 0x33;
        cpu.VariantMemory!.LoadRam(original);
        var snapshot = cpu.Snapshot();
        var changed = new byte[64];
        changed[0] = 0x99;
        cpu.VariantMemory.LoadRam(changed);

        var restored = Build1804(rom);
        restored.Restore(snapshot);

        Assert.Equal((byte)0x33, restored.VariantMemory!.Ram.Span[0]);
        Assert.Equal((byte)0x99, cpu.VariantMemory.Ram.Span[0]);
    }

    [Fact]
    public void Snapshot_preserves_timer_and_interrupt_enable_state()
    {
        var cpu = Build1805();
        cpu.State.Counter = 0x12;
        cpu.State.CounterHolding = 0x34;
        cpu.State.CounterPrescaler = 7;
        cpu.State.CounterMode = CounterTimerMode.Event2;
        cpu.State.CounterInterrupt = true;
        cpu.State.CounterInterruptEnable = false;
        cpu.State.ExternalInterruptEnable = false;
        cpu.State.ToggleQ = true;
        var snapshot = cpu.Snapshot();

        var restored = Build1805();
        restored.Restore(snapshot);

        Assert.Equal((byte)0x12, restored.State.Counter);
        Assert.Equal((byte)0x34, restored.State.CounterHolding);
        Assert.Equal((byte)7, restored.State.CounterPrescaler);
        Assert.Equal(CounterTimerMode.Event2, restored.State.CounterMode);
        Assert.True(restored.State.CounterInterrupt);
        Assert.False(restored.State.CounterInterruptEnable);
        Assert.False(restored.State.ExternalInterruptEnable);
        Assert.True(restored.State.ToggleQ);
    }

    [Fact]
    public void Restore_rejects_an_invalid_variant_mode_and_prescaler()
    {
        var cpu = Build1805();
        var valid = cpu.Snapshot();
        var invalidMode = new CpuSnapshot(
            valid.Model,
            valid.Profile,
            valid.RegistrySignature,
            valid.MemorySignature,
            valid.Registers.Span,
            valid.InternalRam.Span,
            valid.InternalRomFingerprint,
            valid.D,
            valid.DF,
            valid.P,
            valid.X,
            valid.IE,
            valid.I,
            valid.N,
            valid.Q,
            valid.T,
            valid.Cycle,
            valid.NextCycle,
            CpuMode.Load,
            valid.Stage,
            valid.TempHigh,
            valid.TempLow,
            valid.ExtendedPrefixPending,
            valid.Counter,
            valid.CounterHolding,
            valid.CounterPrescaler,
            valid.CounterMode,
            valid.CounterInterrupt,
            valid.CounterInterruptEnable,
            valid.ExternalInterruptEnable,
            valid.ToggleQ,
            valid.Dma,
            valid.Opcode,
            valid.ExtendedOpcode,
            valid.TrapOpcode,
            valid.TrapAddress,
            valid.TotalClocks,
            valid.IsIdle);
        var invalidPrescaler = new CpuSnapshot(
            valid.Model,
            valid.Profile,
            valid.RegistrySignature,
            valid.MemorySignature,
            valid.Registers.Span,
            valid.InternalRam.Span,
            valid.InternalRomFingerprint,
            valid.D,
            valid.DF,
            valid.P,
            valid.X,
            valid.IE,
            valid.I,
            valid.N,
            valid.Q,
            valid.T,
            valid.Cycle,
            valid.NextCycle,
            valid.Mode,
            valid.Stage,
            valid.TempHigh,
            valid.TempLow,
            valid.ExtendedPrefixPending,
            valid.Counter,
            valid.CounterHolding,
            (byte)32,
            valid.CounterMode,
            valid.CounterInterrupt,
            valid.CounterInterruptEnable,
            valid.ExternalInterruptEnable,
            valid.ToggleQ,
            valid.Dma,
            valid.Opcode,
            valid.ExtendedOpcode,
            valid.TrapOpcode,
            valid.TrapAddress,
            valid.TotalClocks,
            valid.IsIdle);

        Assert.Throws<ArgumentException>(() => cpu.Restore(invalidMode));
        Assert.Throws<ArgumentException>(() => cpu.Restore(invalidPrescaler));
    }

    [Fact]
    public void Restore_rejects_a_snapshot_with_a_different_rom_image()
    {
        var first = Build1804(new byte[2048]);
        var secondRom = new byte[2048];
        secondRom[0] = 0xAA;
        var second = Build1804(secondRom);
        var snapshot = first.Snapshot();

        Assert.Throws<ArgumentException>(() => second.Restore(snapshot));
    }

    [Fact]
    public void Restore_rejects_a_different_internal_memory_layout()
    {
        var rom = new byte[2048];
        var first = Build1804(rom);
        var second = Build1804(rom, ramStart: 0x0240);
        var snapshot = first.Snapshot();

        Assert.Throws<ArgumentException>(() => second.Restore(snapshot));
    }

    [Fact]
    public void Restore_rejects_a_snapshot_from_a_different_variant()
    {
        var snapshot = Build1804(new byte[2048]).Snapshot();
        var cpu1805 = Build1805();

        Assert.Throws<ArgumentException>(() => cpu1805.Restore(snapshot));
    }

    [Fact]
    public void Models_without_internal_ram_snapshot_an_empty_buffer()
    {
        var cpu = CpuBuilder.Cdp1806Ac()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .Build();

        var snapshot = cpu.Snapshot();

        Assert.Equal("CDP1806AC", snapshot.Model);
        Assert.True(snapshot.InternalRam.IsEmpty);
        Assert.Equal(string.Empty, snapshot.InternalRomFingerprint);
        Assert.Null(cpu.VariantMemory);
    }

    [Fact]
    public void Snapshot_copies_internal_ram_defensively()
    {
        var cpu = Build1805();
        var ram = new byte[64];
        ram[0] = 0x01;
        cpu.VariantMemory!.LoadRam(ram);
        var snapshot = cpu.Snapshot();
        ram[0] = 0xFF;
        cpu.VariantMemory.LoadRam(ram);

        Assert.Equal((byte)0x01, snapshot.InternalRam.Span[0]);
    }

    private static Cpu Build1804(byte[] rom, ushort ramStart = 0x0200) => CpuBuilder.Cdp1804Ac()
        .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
        .WithIo(new StubIoBus())
        .WithDma(new StubDmaBus())
        .WithInternalRom(rom)
        .WithInternalRam(ramStart)
        .Build();

    private static Cpu Build1805() => CpuBuilder.Cdp1805Ac()
        .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
        .WithIo(new StubIoBus())
        .WithDma(new StubDmaBus())
        .WithInternalRam(0x0200)
        .Build();

    private static string ExpectedFingerprint(byte[] rom) =>
        Convert.ToHexString(SHA256.HashData(rom)).ToLowerInvariant();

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
