using WpfApp4.Emu.Machines.Atom;
using WpfApp4.Emu.Abstractions.Keyboard;
using Xunit;

namespace WpfApp4.Emu.Machines.Atom.Tests;

public sealed class AtomTapeRecordingTests
{
    [Fact]
    public void RomSavesAndReloadsMemoryThroughRecordedWave()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "atom", "basic.rom"));
        if (!File.Exists(path)) return;
        var machine = AtomMachine.Create(basicRom: File.ReadAllBytes(path));
        void Frames(int count)
        {
            for (int i = 0; i < count; i++) machine.StepFrame();
        }
        void Key(PcKey key, PcKeyModifiers modifiers = PcKeyModifiers.None)
        {
            machine.SetPcKey(key, modifiers, true);
            Frames(4);
            machine.SetPcKey(key, modifiers, false);
            Frames(4);
        }
        void Type(string text)
        {
            foreach (char c in text)
            {
                if (c == '*') Key(PcKey.D8, PcKeyModifiers.Shift);
                else if (c == '"') Key(PcKey.D2, PcKeyModifiers.Shift);
                else if (c == ' ') Key(PcKey.Space);
                else if (c is >= 'A' and <= 'Z') Key(Enum.Parse<PcKey>(c.ToString()));
                else Key(Enum.Parse<PcKey>("D" + c));
            }
            Key(PcKey.Enter);
        }

        Frames(60);
        byte[] expected = [0xA9, 0x42, 0x8D, 0x00, 0x06, 0x60];
        for (int i = 0; i < expected.Length; i++) machine.Bus.Write((ushort)(0x3000 + i), expected[i]);
        Type("*SAVE \"TEST\" 3000 3006");
        machine.Bus.TapeRecorder.Start();
        Key(PcKey.Space);
        Frames(1500);
        machine.Bus.TapeRecorder.Stop();
        byte[] wave = machine.Bus.TapeRecorder.ToWave(AtomBus.ClockHz);
        Assert.True(wave.Length > 44);
        for (int i = 0; i < expected.Length; i++) machine.Bus.Write((ushort)(0x3000 + i), 0);
        Assert.All(Enumerable.Range(0x3000, expected.Length), a => Assert.Equal(0, machine.Bus.Peek((ushort)a)));
        Type("*LOAD \"TEST\"");
        machine.Bus.Cassette.Load(wave, true);
        machine.Bus.Cassette.Play();
        Key(PcKey.Space);
        Frames(1500);
        Assert.Equal(expected, Enumerable.Range(0x3000, expected.Length).Select(a => machine.Bus.Peek((ushort)a)).ToArray());
        machine.Cpu.SetRegister("PC", 0x3000);
        machine.Machine.Run(12, CancellationToken.None);
        Assert.Equal(0x42, machine.Bus.Peek(0x0600));
    }

    [Fact]
    public void RecordsGateAndCarrierAndRestoresPosition()
    {
        AtomBus bus = new();
        bus.TapeRecorder.Start();
        bus.Write(0xb002, 0);
        bus.Advance(1000);
        Assert.False(bus.TapeRecorder.Capture().Edges[0].Level);
        bus.Write(0xb002, 1);
        bus.Advance(1000);
        Assert.True(bus.TapeRecorder.Capture().Edges[1].Level);
        var snapshot = bus.CaptureState();
        bus.Write(0xb002, 3);
        bus.Advance(1000);
        Assert.True(bus.TapeRecorder.Capture().Edges.Length > 3);
        bus.RestoreState(snapshot);
        Assert.Equal(2000, bus.TapeRecorder.Capture().Cycles);
        bus.TapeRecorder.Stop();
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(bus.TapeRecorder.ToWave(AtomBus.ClockHz), 0, 4));
    }

    [Fact]
    public void PpiBitSetResetControlsCassetteGate()
    {
        AtomBus bus = new();
        bus.TapeRecorder.Start();
        bus.Write(0xb003, 0x01);
        bus.Advance(1000);
        bus.Write(0xb003, 0x00);
        bus.Advance(1000);
        var edges = bus.TapeRecorder.Capture().Edges;
        Assert.True(edges[0].Level);
        Assert.False(edges[1].Level);
    }
}
