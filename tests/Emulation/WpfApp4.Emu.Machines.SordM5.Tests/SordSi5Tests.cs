using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordSi5Tests
{
    [Fact]
    public void ReceiveOverrunCanBeClearedAndInternalResetRestoresModeSelection()
    {
        SordM5Bus bus = new();
        bus.SetSi5Attached(true);
        bus.Out(2, 0x47);
        bus.Out(2, 1);
        bus.Out(0x61, 0x4d);
        bus.Out(0x61, 0x04);
        Assert.True(bus.Si5!.TryReceive(0x41));
        Assert.True(bus.Si5.TryReceive(0x42));
        bus.Advance(160);
        Assert.Equal(0x97, bus.In(0x61));
        Assert.Equal(0x42, bus.In(0x60));
        bus.Out(0x61, 0x14); // Error reset, receiver still enabled.
        Assert.Equal(0x85, bus.In(0x61));
        bus.Out(0x61, 0x40); // Internal reset returns to mode instruction.
        Assert.Equal(0x85, bus.In(0x61));
        bus.Out(0x61, 0x4d);
        bus.Out(0x61, 0x01);
        bus.Out(0x60, 0x43);
        byte? sent = null;
        bus.Si5.Transmitted += value => sent = value;
        bus.Advance(80);
        Assert.Equal((byte)0x43, sent);
    }

    [Fact]
    public void TransmitHoldingRegisterQueuesNextCharacterAndSurvivesRestore()
    {
        SordM5Bus bus = new();
        bus.SetSi5Attached(true);
        bus.Out(2, 0x47);
        bus.Out(2, 1);
        bus.Out(0x61, 0x4d);
        bus.Out(0x61, 0x04); // Receiver enabled, transmitter disabled.
        bus.Out(0x60, 0x41);
        Assert.Equal(0x84, bus.In(0x61));
        bus.Advance(80);
        bus.Out(0x61, 0x05);
        bus.Advance(16); // First character enters the shift register.
        Assert.Equal(0x81, bus.In(0x61));
        bus.Out(0x60, 0x42);
        Assert.Equal(0x80, bus.In(0x61));
        var state = bus.CaptureState();

        SordM5Bus restored = new();
        restored.RestoreState(state);
        List<byte> sent = [];
        restored.Si5!.Transmitted += sent.Add;
        restored.Advance(144);
        Assert.Equal(0x85, restored.In(0x61));
        Assert.Collection(sent, first => Assert.Equal(0x41, first), second => Assert.Equal(0x42, second));
    }

    [Fact]
    public void TerminalCartridgeRunsWithSerialLoopback()
    {
        byte[] monitor = new byte[8192];
        monitor[0] = 0xc3; monitor[1] = 0x00; monitor[2] = 0x20; // JP 2000h
        byte[] terminal = new byte[7168];
        byte[] program = [0x3e, 0x47, 0xd3, 0x02, 0x3e, 0x02, 0xd3, 0x02,
            0x3e, 0x4d, 0xd3, 0x61, 0x3e, 0x05, 0xd3, 0x61, 0x3e, 0x5a, 0xd3, 0x60,
            0xdb, 0x61, 0xe6, 0x02, 0x28, 0xfa, 0xdb, 0x60, 0x32, 0x00, 0x70, 0x76];
        program.CopyTo(terminal, 0);
        terminal[^1] = 0xa5;
        var machine = SordM5Machine.Create(monitor, terminal);
        machine.Bus.SetSi5Attached(true);
        var serial = machine.Bus.Si5!;
        serial.Transmitted += value => serial.TryReceive(value);
        Assert.Equal(0xa5, machine.Bus.Read(0x3bff));
        Assert.Equal(0xff, machine.Bus.Read(0x3c00));
        machine.Machine.Run(10000, CancellationToken.None);
        Assert.Equal(0x5a, machine.Bus.Read(0x7000));
    }

    [Fact]
    public void SerialIsOptionalAndMirrorsDataAndControl()
    {
        SordM5Bus bus = new();
        Assert.Equal(0xff, bus.In(0x61));

        bus.SetSi5Attached(true);
        Assert.Equal(0x85, bus.In(0x6f));
        byte? transmitted = null;
        bus.Si5!.Transmitted += value => transmitted = value;
        bus.Out(0x6f, 0x4d); // 8N1 x1
        bus.Out(0x61, 0x01);
        bus.Out(0x6e, 0x5a);
        bus.Advance(1000);
        Assert.Null(transmitted);

        bus.Out(2, 0x47); // Counter, external clock / 8
        bus.Out(2, 2);
        bus.Advance(159);
        Assert.Null(transmitted);
        bus.Advance(1);
        Assert.Equal((byte)0x5a, transmitted);
        Assert.Equal(0x85, bus.In(0x61));

        bus.SetSi5Attached(false);
        Assert.Equal(0xff, bus.In(0x6f));
    }

    [Fact]
    public void ReceiveResumesFromSnapshotAndInterruptsOnCtcChannelZero()
    {
        SordM5Bus bus = new();
        bus.SetSi5Attached(true);
        bus.Out(0, 0xe0);
        bus.Out(0, 0xcd); // M5 Terminal selects falling-edge counter mode on EXINT.
        bus.Out(0, 1);
        bus.Out(1, 0xd7); // The other channel's edge selection must not affect EXINT.
        bus.Out(1, 1);
        bus.Out(2, 0x47);
        bus.Out(2, 1);
        bus.Out(0x61, 0x4d);
        bus.Out(0x61, 0x04);
        Assert.True(bus.Si5!.TryReceive(0xa6));
        bus.Advance(27);

        SordM5Bus restored = new();
        restored.RestoreState(bus.CaptureState());
        byte? vector = null;
        restored.AttachVectorInterrupt(value => vector = value);
        restored.Advance(52);
        Assert.Null(vector);
        restored.Advance(1);
        Assert.Equal((byte)0xe0, vector);
        Assert.Equal(0x87, restored.In(0x61));
        Assert.Equal(0xa6, restored.In(0x6c));
        Assert.Equal(0x85, restored.In(0x61));

        restored.Reset();
        Assert.NotNull(restored.Si5);
        Assert.Equal(0x85, restored.In(0x61));
    }

    [Fact]
    public void ReceivesSerialVectorAheadOfPendingTimer()
    {
        var m5 = SordM5Machine.Create();
        var bus = m5.Bus;
        m5.Cpu.SetRegister("I", 0x70);
        m5.Cpu.SetRegister("IM", 2);
        m5.Cpu.SetRegister("IFF1", 1);
        m5.Cpu.SetRegister("SP", 0x7ff0);
        bus.Write(0x7000, 0x10);
        bus.Write(0x7001, 0x70);
        bus.Write(0x7002, 0x20);
        bus.Write(0x7003, 0x70);
        bus.SetSi5Attached(true);
        bus.Out(0, 0xcd);
        bus.Out(0, 1);
        bus.Out(1, 0x87);
        bus.Out(1, 1);
        bus.Out(2, 0x47);
        bus.Out(2, 1);
        bus.Out(0x61, 0x4d);
        bus.Out(0x61, 4);
        Assert.True(bus.Si5!.TryReceive(0x52));
        bus.Advance(80);
        Assert.True(bus.Si5.ReceiveReady);
        var pending = bus.CaptureState().Ctc!.Pending;
        Assert.True(pending[0]);
        Assert.True(pending[1]);

        _ = m5.Machine.RunInstruction();

        Assert.Equal(0x7010u, m5.Cpu.ProgramCounter);
        pending = bus.CaptureState().Ctc!.Pending;
        Assert.False(pending[0]);
        Assert.True(pending[1]);
    }
}
