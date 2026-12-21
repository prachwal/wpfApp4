using WpfApp4.Emu.Machines.Svi;
using WpfApp4.Emu.Runtime;
using Xunit;

namespace WpfApp4.Emu.Machines.Svi.Tests;

public sealed class SviTapeRecordingTests
{
    [Fact]
    public void TextInputRejectsUnsupportedCharactersBeforeQueuing()
    {
        SviBus bus = new();
        Assert.False(bus.TypeText("CLOAD!"));
        Assert.False(bus.TypeText(""));
        Assert.True(bus.TypeText("CLOAD \"TEST\"\r\n"));
    }

    [Fact]
    public void BasicSavesAndReloadsRecordedWaveWithLocalBios()
    {
        string romPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "svi", "bios.rom"));
        if (!File.Exists(romPath)) return;
        var machine = SviMachine.Create(File.ReadAllBytes(romPath));
        void Frames(int count) { for (int i = 0; i < count; i++) machine.StepFrame(); }
        void Type(string text)
        {
            Assert.True(machine.Bus.TypeText(text));
            Frames(text.Length * 10 + 10);
        }
        Frames(300);
        Type("10 PRINT 12345\n");
        machine.Bus.TapeRecorder.Start();
        Type("CSAVE \"TEST\"\n");
        Frames(1000);
        machine.Bus.TapeRecorder.Stop();
        Assert.True(machine.Bus.TapeRecorder.Capture().Edges.Length > 10);
        byte[] wave = machine.Bus.TapeRecorder.ToWave(SviBus.ClockHz);
        Assert.True(wave.Length > 44100);
        Type("NEW\n");
        Assert.True(machine.Bus.Cassette.Load(wave));
        Type("CLOAD \"TEST\"\n");
        Frames(1000);
        Type("CLS\nRUN\n");
        Frames(100);
        int screenBase = (machine.Bus.Vdp.Registers[2] & 15) * 0x400;
        string screen = new(machine.Bus.Vdp.Vram.AsSpan(screenBase, 960).ToArray().Select(b => (char)(b < 32 ? b + 32 : b)).ToArray());
        Assert.Contains("12345", screen, StringComparison.Ordinal);
    }

    [Fact]
    public void RecordedWaveLoadsNamedProgramWithLocalBios()
    {
        string romPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "svi", "bios.rom"));
        if (!File.Exists(romPath)) return;
        byte[] marker = [.. Enumerable.Repeat((byte)0x55, 16), 0x7f];
        byte[] header = [.. Enumerable.Repeat((byte)0xd3, 10), .. "TEST  "u8, 0xff, 0];
        byte[] image = [.. marker, .. header, .. marker, 0, 10, 0, .. "ZXQPAYLOAD"u8, .. new byte[8]];
        SviCassetteDeck source = new();
        Assert.True(source.Load(image));
        CassetteSignalRecorder recorder = new();
        recorder.Start();
        while (source.Playing)
        {
            source.Advance(100, true);
            recorder.Advance(100, source.InputHigh, true);
        }
        recorder.Stop();

        var machine = SviMachine.Create(File.ReadAllBytes(romPath));
        for (int i = 0; i < 300; i++) machine.StepFrame();
        Assert.True(machine.Bus.Cassette.Load(recorder.ToWave(SviBus.ClockHz)));
        foreach (string key in new[] { "C", "L", "O", "A", "D", "Enter" })
        {
            machine.SetKey(key, true);
            for (int i = 0; i < 5; i++) machine.StepFrame();
            machine.SetKey(key, false);
            for (int i = 0; i < 5; i++) machine.StepFrame();
        }
        for (int i = 0; i < 500; i++) machine.StepFrame();
        byte[] ram = new byte[65536];
        for (int i = 0; i < ram.Length; i++) ram[i] = machine.Bus.Read((ushort)i);
        Assert.Contains(Convert.ToHexString("ZXQPAYLOAD"u8), Convert.ToHexString(ram), StringComparison.Ordinal);
    }

    [Fact]
    public void WavePlaybackRestoresPositionAndRejectsInvalidInput()
    {
        CassetteSignalRecorder recorder = new();
        recorder.Start();
        recorder.Advance(1000, true, true);
        recorder.Advance(1000, false, true);
        recorder.Advance(1000, true, true);
        recorder.Stop();
        SviCassetteDeck deck = new();
        Assert.True(deck.Load(recorder.ToWave(SviBus.ClockHz)));
        deck.Advance(500, true);
        var state = deck.Capture();
        deck.Advance(1000, true);
        bool level = deck.InputHigh;
        deck.Restore(state);
        deck.Advance(1000, true);
        Assert.Equal(level, deck.InputHigh);
        deck.Advance(100000, true);
        var ended = deck.Capture();
        deck.Restore(ended);
        Assert.False(deck.Playing);
        Assert.Throws<InvalidDataException>(() => deck.Load("RIFF"u8));
    }

    [Fact]
    public void RecordsPortCOnlyWhileMotorRunsIncludingBitCommands()
    {
        SviBus bus = new();
        bus.TapeRecorder.Start();
        bus.Out(0x9a, 0x30);
        bus.Advance(1000);
        Assert.False(bus.TapeRecorder.HasSignal);
        bus.Out(0x9b, 0x08); // Reset PC4, motor on.
        bus.Advance(1000);
        bus.Out(0x9b, 0x0a); // Reset PC5.
        bus.Advance(1000);
        var state = bus.CaptureState();
        var recording = bus.TapeRecorder.Capture();
        Assert.Equal(2000, recording.Cycles);
        Assert.True(recording.Edges[0].Level);
        Assert.False(recording.Edges[1].Level);
        bus.Advance(1000);
        bus.RestoreState(state);
        Assert.Equal(2000, bus.TapeRecorder.Capture().Cycles);
    }
}
