using System.Globalization;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Machines.Pet;
using WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;

namespace WpfApp4.Emu.Machines.Pet.Tests;

public sealed class SuperPetMachineTests
{
    [Fact]
    public void BankWindow_ShouldKeepSixteenIndependentFourKilobyteBanks()
    {
        var built = SuperPetMachine.Create(CreateRoms());
        var bus = (SuperPetBus)built.Machine.Bus;

        bus.Write(0x9000, 0x21);
        bus.Write(0xEFFC, 0x81);
        bus.Write(0x9000, 0x42);
        bus.Read(0x9000).Should().Be(0x42);
        bus.Write(0xEFFC, 0x80);
        bus.Read(0x9000).Should().Be(0x21);
        bus.Write(0xEFFC, 0x8F);
        bus.Write(0x9FFF, 0x7E);
        bus.Read(0x9FFF).Should().Be(0x7E);
    }

    [Fact]
    public void SystemLatch_ShouldSwitchBetween6502And6809WithoutLosingCpuState()
    {
        var roms = CreateRoms();
        var waterloo = roms.Waterloo6809.ToArray();
        waterloo[0] = 0x86; // LDA #$01 selects the 6502 on the system latch
        waterloo[1] = 0x01;
        waterloo[2] = 0xB7; // STA $EFF8
        waterloo[3] = 0xEF;
        waterloo[4] = 0xF8;
        waterloo[0x5FFE] = 0xA0;
        waterloo[0x5FFF] = 0x00;
        var kernal = roms.Pet.Kernal.ToArray();
        byte[] select6809 = [0xA9, 0x80, 0x8D, 0xFC, 0xEF, 0xA9, 0x00, 0x8D, 0xF8, 0xEF];
        select6809.CopyTo(kernal, 0);
        var built = SuperPetMachine.Create(roms with
        {
            Pet = roms.Pet with { Kernal = kernal },
            Waterloo6809 = waterloo
        });
        var bus = (SuperPetBus)built.Machine.Bus;
        var cpu = (IDebuggableCpu)built.Machine.Cpu;

        cpu.Name.Should().Contain("6502");
        built.Machine.Run(12, CancellationToken.None);
        cpu.Name.Should().Contain("6809");
        cpu.ProgramCounter.Should().Be(0xA000);
        built.Machine.Run(7, CancellationToken.None);
        cpu.Name.Should().Contain("6502");
        cpu.ProgramCounter.Should().Be(0xF00A);
    }

    [Fact]
    public void SuperPetControlRegisters_ShouldDecodeAtEff8AndEffc()
    {
        var built = SuperPetMachine.Create(CreateRoms());
        var bus = (SuperPetBus)built.Machine.Bus;

        bus.Write(0xEEFC, 0x85);
        bus.SelectedBank.Should().Be(0);
        bus.Write(0xEEF8, 0x00);
        bus.Is6809Active.Should().BeFalse();

        bus.Write(0xEFFC, 0x85);
        bus.SelectedBank.Should().Be(5);
        bus.Write(0xEFF8, 0x00);
        bus.Is6809Active.Should().BeTrue();
    }

    [Fact]
    public void SuperPetLatches_ShouldDecodeTheirFullAddressRanges()
    {
        var built = SuperPetMachine.Create(CreateRoms());
        var bus = (SuperPetBus)built.Machine.Bus;

        bus.Write(0xEFFD, 0x85);
        bus.SelectedBank.Should().Be(5);
        bus.Write(0x9000, 0x42);
        bus.Write(0xEFFB, 0x00);
        bus.Is6809Active.Should().BeTrue();

        bus.Write(0xEFFF, 0x01);
        bus.Read(0x9000).Should().Be(bus.Pet.Read(0x9000));
        bus.Write(0xEFFE, 0x00);
        bus.Read(0x9000).Should().Be(0x42);
    }

    [Fact]
    public void Acia_ShouldExposeRegistersAndReceiveAByteSentByTheFarEnd()
    {
        var built = SuperPetMachine.Create(CreateRoms());
        var bus = (SuperPetBus)built.Machine.Bus;

        var acia = bus.Acia;
        acia.FarSettings = new SerialLineSettings(19200);
        acia.SetDeviceLines(new SerialDeviceLines(true, true, true, false));
        bus.Write(SuperPetBus.AciaAddress + 3, 0x1F); // 19200 baud, 8N1
        bus.Write(SuperPetBus.AciaAddress + 2, 0x09); // DTR, receiver interrupt enabled, RTS low
        acia.TrySendToComputer(0x5A);
        for (var i = 0; i < 2000; i += 4) acia.Advance(4); // stepped like the machine's CPU slices

        (bus.Read(SuperPetBus.AciaAddress + 1) & 0x88).Should().Be(0x88, "RX is full and its IRQ is pending");
        bus.Read(SuperPetBus.AciaAddress).Should().Be(0x5A);
        (bus.Read(SuperPetBus.AciaAddress + 1) & 0x08).Should().Be(0, "reading RX clears the receive-full flag");
    }

    [Fact]
    public void Snapshot_WithTheOlderAciaSection_StillRestores()
    {
        var built = SuperPetMachine.Create(CreateRoms());
        var bus = (SuperPetBus)built.Machine.Bus;
        bus.Write(SuperPetBus.AciaAddress + 3, 0x1E);
        bus.Write(SuperPetBus.AciaAddress + 2, 0x0B);
        var sections = new Dictionary<string, byte[]>(((IMachineSnapshot)built.Machine.Cpu).CaptureSections());
        // Drop the fields that the older save format did not have.
        var board = JsonNode.Parse(sections["superpet"])!;
        var acia = board["Acia"]!.AsObject();
        foreach (var name in new[] { "Arriving", "ShiftData", "FromEndpoint", "IdleIrqCycles", "TransmitOwn", "TransmitFar",
                     "TransmitWire", "ReceiveOwn", "ReceiveFar", "ReceiveWire" })
            acia.Remove(name);
        sections["superpet"] = System.Text.Encoding.UTF8.GetBytes(board.ToJsonString());

        var other = SuperPetMachine.Create(CreateRoms());
        ((IMachineSnapshot)other.Machine.Cpu).RestoreSections(sections);
        var restored = (SuperPetBus)other.Machine.Bus;

        restored.Read(SuperPetBus.AciaAddress + 2).Should().Be(0x0B);
        restored.Read(SuperPetBus.AciaAddress + 3).Should().Be(0x1E);
    }

    [Fact]
    public void Dongle6702_ShouldExposeResetValueAndAdvanceOnAlternatingWrites()
    {
        var built = SuperPetMachine.Create(CreateRoms());
        var bus = (SuperPetBus)built.Machine.Bus;

        bus.Read(0xEFE0).Should().Be(0xD6);
        bus.Read(0xEFE3).Should().Be(0xD6);
        bus.Write(0xEFE1, 0x01); // Wrong phase: the first accepted write must be even.
        bus.Read(0xEFE0).Should().Be(0xD6);

        for (var i = 0; i < 32; i++)
        {
            bus.Write(0xEFE0, 0x00);
            bus.Write(0xEFE2, 0x01);
        }

        bus.Read(0xEFE0).Should().NotBe(0xD6);
        built.Machine.Reset();
        bus.Read(0xEFE0).Should().Be(0xD6);
    }

    [Fact]
    public void RunSteadyState_ShouldAllocateNoManagedBytesForEitherCpu()
    {
        var roms = CreateRoms();
        var kernal = roms.Pet.Kernal.ToArray();
        byte[] loop6502 = [0x4C, 0x00, 0xF0]; // JMP $F000
        loop6502.CopyTo(kernal, 0);
        var waterloo = roms.Waterloo6809.ToArray();
        waterloo[0] = 0x20; // BRA -2
        waterloo[1] = 0xFE;
        waterloo[0x5FFE] = 0xA0;
        waterloo[0x5FFF] = 0x00;
        var built = SuperPetMachine.Create(roms with
        {
            Pet = roms.Pet with { Kernal = kernal },
            Waterloo6809 = waterloo
        });
        var bus = (SuperPetBus)built.Machine.Bus;
        bus.Pet.Speaker.Advance(1_100_000);

        static long MeasureAllocations(WpfApp4.Emu.Runtime.Machine machine)
        {
            machine.Run(10_000, CancellationToken.None);
            var cyclesBefore = machine.TotalCpuCycles;
            var before = GC.GetAllocatedBytesForCurrentThread();
            var result = machine.Run(10_000, CancellationToken.None);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(WpfApp4.Emu.Runtime.StopReason.BudgetReached, result.Reason);
            machine.TotalCpuCycles.Should().BeGreaterThan(cyclesBefore);
            return allocated;
        }

        bus.Write(SuperPetBus.SystemRegister, 0x0B);
        bus.Is6809Active.Should().BeFalse();
        var allocations6502 = MeasureAllocations(built.Machine);
        bus.Write(SuperPetBus.SystemRegister, 0x0A);
        bus.Is6809Active.Should().BeTrue();
        var allocations6809 = MeasureAllocations(built.Machine);

        allocations6502.Should().Be(0, "the 6502 steady-state run loop should not allocate managed memory");
        allocations6809.Should().Be(0, "the 6809 steady-state run loop should not allocate managed memory");
    }

    private static SuperPetRomSet CreateRoms()
    {
        var kernal = Enumerable.Repeat((byte)0xEA, PetRomSet.KernalSize).ToArray();
        kernal[^4] = 0x00;
        kernal[^3] = 0xF0;
        kernal[^2] = 0x00;
        kernal[^1] = 0xF0;
        return new SuperPetRomSet(
            new PetRomSet(new byte[0x3000], new byte[0x800], kernal, new byte[PetRomSet.CharactersSize]),
            new byte[SuperPetRomSet.WaterlooRomSize]);
    }
}
