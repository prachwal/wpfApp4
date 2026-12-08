using WpfApp4.Emu.Machines.Console68000;

namespace WpfApp4.Emu.Machines.Console68000.Tests;

public sealed class Console68000MachineTests
{
    [Fact]
    public void ResetVectorsStartInFirmwareWithStackAtTopOfRam()
    {
        Console68000Machine machine = Console68000Machine.Create(_ => { });
        Assert.Equal(0x00F00008u, machine.Machine.Cpu.ProgramCounter);
        Assert.Equal(0x000FFFF0u, (uint)((machine.Bus.DirectRam[0] << 24) | (machine.Bus.DirectRam[1] << 16) | (machine.Bus.DirectRam[2] << 8) | machine.Bus.DirectRam[3]));
    }

    [Fact]
    public void RomIsReadOnlyAndBinaryCanBeLoadedIntoRam()
    {
        Console68000Machine machine = Console68000Machine.Create(_ => { });
        byte original = machine.Bus.Read(Console68000Bus.RomStart);
        machine.Bus.Write(Console68000Bus.RomStart, 0);
        Assert.Equal(original, machine.Bus.Read(Console68000Bus.RomStart));
        machine.LoadBinary([0x4E, 0x71], 0x1000);
        Assert.Equal(new byte[] { 0x4E, 0x71 }, machine.Bus.DirectRam.AsSpan(0x1000, 2).ToArray());
    }

    [Fact]
    public void ConsoleRegistersOutputAndInput()
    {
        List<byte> output = [];
        Console68000Bus bus = new(Console68000Firmware.BuildRom(), output.Add);
        bus.Write(Console68000Bus.OutputAddress, (byte)'A');
        bus.EnqueueInput((byte)'B');
        Assert.Equal((byte)'A', Assert.Single(output));
        Assert.Equal(1, bus.Read(Console68000Bus.StatusAddress));
        Assert.Equal((byte)'B', bus.Read(Console68000Bus.InputAddress));
        Assert.Equal(0, bus.Read(Console68000Bus.StatusAddress));
    }

    [Fact]
    public void BootFirmwarePrintsBanner()
    {
        List<byte> output = [];
        Console68000Machine machine = Console68000Machine.Create(output.Add);
        machine.Reset();
        machine.Machine.Run(10_000, CancellationToken.None);
        Assert.Equal(System.Text.Encoding.ASCII.GetBytes("68000> "), output);
    }

    [Fact]
    public void FirmwareEchoesQueuedKeyboardInput()
    {
        List<byte> output = [];
        Console68000Machine machine = Console68000Machine.Create(output.Add);
        string trace = "";
        for (int i = 0; i < 80 && machine.Machine.Cpu.ProgramCounter != 0; i++) { trace += $"{machine.Machine.Cpu.ProgramCounter:X6} "; machine.Machine.RunInstruction(); }
        machine.Bus.EnqueueInput((byte)'A');
        for (int i = 0; i < 30 && machine.Machine.Cpu.ProgramCounter != 0; i++) { trace += $"{machine.Machine.Cpu.ProgramCounter:X6} "; machine.Machine.RunInstruction(); }
        Assert.True(output.Contains((byte)'A'), $"PC={machine.Machine.Cpu.ProgramCounter:X6}; trace={trace}; output={System.Text.Encoding.ASCII.GetString([.. output])}");
    }

    [Fact]
    public void FirmwareHelpCommandPrintsAvailableMonitorCommands()
    {
        List<byte> output = [];
        Console68000Machine machine = Console68000Machine.Create(output.Add);
        machine.Machine.Run(10_000, CancellationToken.None);
        output.Clear();
        machine.Bus.EnqueueInput((byte)'?');
        machine.Machine.Run(20_000, CancellationToken.None);
        Assert.Contains("D dump 001000-00100F", System.Text.Encoding.ASCII.GetString([.. output]));
        Assert.Contains("G runs 001000", System.Text.Encoding.ASCII.GetString([.. output]));
        Assert.Contains("M writes next byte to 001000", System.Text.Encoding.ASCII.GetString([.. output]));
    }

    [Fact]
    public void FirmwareDCommandOutputsSixteenBytesFromAddress1000()
    {
        List<byte> output = [];
        Console68000Machine machine = Console68000Machine.Create(output.Add);
        machine.Machine.Run(10_000, CancellationToken.None);
        byte[] pattern = [.. Enumerable.Range(0, 16).Select(static value => (byte)('A' + value))];
        pattern.CopyTo(machine.Bus.DirectRam, 0x1000);
        machine.Bus.EnqueueInput((byte)'D');
        machine.Machine.Run(30_000, CancellationToken.None);
        byte[] bytes = [.. output];
        Assert.True(ContainsSequence(bytes, pattern), System.Text.Encoding.ASCII.GetString(bytes));
    }

    [Fact]
    public void FirmwareMCommandWritesTheNextTypedByteAtAddress1000()
    {
        Console68000Machine machine = Console68000Machine.Create(_ => { });
        machine.Machine.Run(10_000, CancellationToken.None);
        machine.Bus.EnqueueInput((byte)'M');
        machine.Bus.EnqueueInput((byte)'Z');
        machine.Machine.Run(10_000, CancellationToken.None);
        Assert.Equal((byte)'Z', machine.Bus.DirectRam[0x1000]);
    }

    [Fact]
    public void FirmwareGCommandJumpsToAddress1000()
    {
        Console68000Machine machine = Console68000Machine.Create(_ => { });
        machine.Machine.Run(10_000, CancellationToken.None);
        machine.Bus.DirectRam[0x1000] = 0x60; // BRA.s -2
        machine.Bus.DirectRam[0x1001] = 0xFE;
        machine.Bus.EnqueueInput((byte)'G');
        machine.Machine.Run(10_000, CancellationToken.None);
        Assert.Equal(0x1000u, machine.Machine.Cpu.ProgramCounter);
    }

    [Fact]
    public void MachineSnapshotRestoresCpuRamAndConsoleRegisters()
    {
        Console68000Machine machine = Console68000Machine.Create(_ => { });
        var cpu = (WpfApp4.Emu.Abstractions.Debugging.IDebuggableCpu)machine.Machine.Cpu;
        cpu.SetRegister("PC", 0x1000);
        machine.Bus.DirectRam[0x1000] = 0x4E;
        machine.Bus.EnqueueInput((byte)'Q');
        machine.Bus.Write(Console68000Bus.ControlAddress, 1);
        Console68000MachineSnapshot snapshot = machine.Capture();

        cpu.SetRegister("PC", 0x2000);
        machine.Bus.DirectRam[0x1000] = 0;
        machine.Bus.ResetInput();
        machine.Restore(snapshot);

        Assert.Equal(0x1000u, machine.Machine.Cpu.ProgramCounter);
        Assert.Equal((byte)0x4E, machine.Bus.DirectRam[0x1000]);
        Assert.Equal((byte)'Q', machine.Bus.Read(Console68000Bus.InputAddress));
        Assert.Equal(1, machine.Bus.Read(Console68000Bus.ControlAddress));
    }

    [Fact]
    public void ControlRegisterIrqEnabledAssertsAndClearsLevelOneInterrupt()
    {
        List<byte> output = [];
        Console68000Machine machine = Console68000Machine.Create(output.Add);
        // Level 1 autovector (vector 25 at $000064) -> $001200
        machine.Bus.DirectRam[0x64] = 0x00; machine.Bus.DirectRam[0x65] = 0x00;
        machine.Bus.DirectRam[0x66] = 0x12; machine.Bus.DirectRam[0x67] = 0x00;
        // Main program at $1000: STOP #$2000; BRA.S -2
        byte[] mainProgram = [0x4E, 0x72, 0x20, 0x00, 0x60, 0xFE];
        // ISR at $1200: MOVE.B $00FF0004,D0; MOVE.B D0,$00FF0000; RTE
        byte[] isr = [0x10, 0x39, 0x00, 0xFF, 0x00, 0x04, 0x13, 0xC0, 0x00, 0xFF, 0x00, 0x00, 0x4E, 0x73];
        machine.LoadBinary(isr, 0x1200);
        machine.LoadProgram(0x1000, mainProgram);
        ((WpfApp4.Emu.Abstractions.Debugging.IDebuggableCpu)machine.Machine.Cpu).SetRegister("SR", 0x2000);

        // Input queued while IrqEnabled=0 must not fire interrupt.
        machine.Bus.EnqueueInput((byte)'A');
        machine.Machine.Run(200, CancellationToken.None);
        Assert.Empty(output);
        Assert.True(machine.Machine.Cpu.Halted);

        // Enable IRQ via $FF0006 -> fires level 1, ISR pops 'A' (emptying queue) and echoes it.
        machine.Bus.Write(Console68000Bus.ControlAddress, 1);
        machine.Machine.Run(200, CancellationToken.None);
        Assert.Equal(new byte[] { (byte)'A' }, output);
        Assert.Equal(0x1004u, machine.Machine.Cpu.ProgramCounter);

        // Disabling IrqEnabled clears pending interrupt when input is queued.
        machine.Bus.Write(Console68000Bus.ControlAddress, 0);
        machine.Bus.EnqueueInput((byte)'B');
        machine.Machine.Run(200, CancellationToken.None);
        Assert.Equal(new byte[] { (byte)'A' }, output);
    }

    private static bool ContainsSequence(byte[] source, byte[] sequence)
    {
        for (int start = 0; start <= source.Length - sequence.Length; start++)
        {
            if (source.AsSpan(start, sequence.Length).SequenceEqual(sequence)) return true;
        }
        return false;
    }
}
