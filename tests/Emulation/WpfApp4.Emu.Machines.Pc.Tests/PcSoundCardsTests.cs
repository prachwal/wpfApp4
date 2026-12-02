using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Głośniczek, AdLib, Sound Blaster 2.0, Covox na LPT1 i port gier: zachowanie portów wzorowane na sprzęcie (wpf-app PcBus).</summary>
public sealed class PcSoundCardsTests(ITestOutputHelper output)
{
    private const int SoundBlasterBase = 0x220;

    private static BuiltMachine Build(PcHardware? hardware = null)
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4); // HLT
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        return PcMachine.Create(profile, bios, hardware);
    }

    /// <summary>Port B jako wyjście (słowo sterujące 99h z BIOS-u IBM), potem bramka timera 2 i bit danych głośniczka.</summary>
    private static void EnableSpeakerTone(PcBus bus, ushort divisor)
    {
        bus.Out(0x63, 0x99);
        bus.Out(0x43, 0xB6); // kanał 2, dostęp młodszy+starszy bajt, tryb 3 (fala prostokątna)
        bus.Out(0x42, (byte)(divisor & 0xFF));
        bus.Out(0x42, (byte)(divisor >> 8));
        bus.Out(0x61, 0x03); // bit 0 = bramka timera 2, bit 1 = dane głośniczka
    }

    /// <summary>Zapis do DSP przy zajętości: DSP odrzuca bajty w oknie ~10 µs, więc sterownik (i test) czeka między nimi.</summary>
    private static void DspWrite(PcBus bus, byte value)
    {
        bus.Out(SoundBlasterBase + 0xC, value);
        bus.Advance(100);
    }

    [Fact]
    public void Speaker_ShouldPlayTimerTwoToneThroughHostAudio()
    {
        var bus = (PcBus)Build().Machine.Bus;
        EnableSpeakerTone(bus, divisor: 1193); // ~1000 Hz

        bus.Speaker.State.Enabled.Should().BeTrue();
        bus.Advance(PcMachine.ClockHz / 10); // 0,1 s
        var samples = new short[4410];
        bus.ReadSamples(samples).Should().Be(samples.Length);

        var changes = 0;
        for (var i = 1; i < samples.Length; i++)
        {
            if (samples[i] == 0 || samples[i - 1] == 0) continue;
            if (Math.Sign(samples[i]) != Math.Sign(samples[i - 1])) changes++;
        }

        changes.Should().BeInRange(190, 210, "a 1 kHz square wave changes sign 200 times in 0,1 s");
        bus.HasAudioStream.Should().BeTrue();
        bus.SampleRate.Should().Be(44_100);
    }

    [Fact]
    public void Speaker_ShouldBeSilentWhileSpeakerDataBitIsOff()
    {
        var bus = (PcBus)Build().Machine.Bus;
        EnableSpeakerTone(bus, divisor: 1193);
        bus.Out(0x61, 0x01); // bramka włączona, dane wyłączone: głośniczek milczy

        bus.Advance(PcMachine.ClockHz / 20);
        var samples = new short[2205];
        bus.ReadSamples(samples);

        samples.All(sample => sample == 0).Should().BeTrue();
    }

    [Fact]
    public void AdLib_ShouldAnswerAtPort388OnlyWhenFitted()
    {
        var with = (PcBus)Build(new PcHardware(AdLib: true)).Machine.Bus;
        var without = (PcBus)Build().Machine.Bus;

        with.AdLib.Should().NotBeNull();
        with.In(0x388).Should().Be(0x06, "OPL2 status with no timer flags");
        without.AdLib.Should().BeNull();
        without.In(0x388).Should().Be(0xFF, "open bus when no card decodes the port");
    }

    [Fact]
    public void SoundBlaster_ShouldResetDspAndAnswerAaAtBasePort()
    {
        var bus = (PcBus)Build(new PcHardware(SoundBlaster: true)).Machine.Bus;

        bus.Out(SoundBlasterBase + 6, 1);
        bus.Out(SoundBlasterBase + 6, 0);

        bus.In(SoundBlasterBase + 0xA).Should().Be(0xAA, "DSP answers AAh after reset");
        bus.SoundBlaster.Should().NotBeNull();
        bus.AdLib.Should().BeSameAs(bus.SoundBlaster, "Sound Blaster 2.0 carries the OPL2 itself");
        bus.In(0x388).Should().Be(0x06, "the same FM chip answers at 388h");
    }

    [Fact]
    public void SoundBlaster_ShouldAbsentWithoutCard()
    {
        var bus = (PcBus)Build().Machine.Bus;

        bus.SoundBlaster.Should().BeNull();
        bus.In(SoundBlasterBase + 0xA).Should().Be(0xFF);
    }

    [Fact]
    public void SoundBlaster_ShouldPlayDmaChannelOneBlockAndRaiseIrq()
    {
        var bus = (PcBus)Build(new PcHardware(SoundBlaster: true)).Machine.Bus;
        const uint address = 0x1000;
        for (uint i = 0; i < 3; i++) bus.Write(address + i, 0xFF);

        bus.Out(0x0A, 0x01); // odmaskowanie kanału 1
        bus.Out(0x0C, 0);
        bus.Out(0x02, 0x00); // adres kanału 1: 1000h
        bus.Out(0x02, 0x10);
        bus.Out(0x83, 0x00); // strona kanału 1
        bus.Out(0x0C, 0);
        bus.Out(0x03, 0x02); // licznik 2 (= 3 bajty)
        bus.Out(0x03, 0x00);

        bus.Out(SoundBlasterBase + 6, 1);
        bus.Out(SoundBlasterBase + 6, 0);
        DspWrite(bus, 0x40); // stała czasu: 8000 Hz
        DspWrite(bus, 0x83);
        DspWrite(bus, 0x14); // odtwarzanie jednego bloku przez DMA
        DspWrite(bus, 0x02);
        DspWrite(bus, 0x00);

        bus.Advance(10_000);

        bus.SoundBlaster!.Blocks.Should().Be(1);
        bus.SoundBlaster.IrqPending.Should().BeTrue();
        bus.SoundBlaster.DmaActive.Should().BeFalse();
        var samples = new short[64];
        bus.ReadSamples(samples);
        samples.Any(sample => sample != 0).Should().BeTrue("the DMA bytes reach the output");
    }

    [Fact]
    public void Covox_ShouldLatchLptDataAndSendItToHostAudio()
    {
        var bus = (PcBus)Build(new PcHardware(Covox: true)).Machine.Bus;

        bus.Out(0x378, 0xFF);

        bus.Covox.Should().NotBeNull();
        bus.Covox!.LastValue.Should().Be(0xFF);
        bus.In(0x378).Should().Be(0xFF, "the LPT1 data latch keeps the byte written for the Covox");
        bus.Lpt1.Should().NotBeNull();
        bus.Advance(PcMachine.ClockHz / 10);
        var samples = new short[8];
        bus.ReadSamples(samples);
        samples[0].Should().BePositive("full-scale DAC output is above zero");
    }

    [Fact]
    public void Covox_ShouldStayQuietAtMidScale()
    {
        var bus = (PcBus)Build(new PcHardware(Covox: true)).Machine.Bus;
        bus.Out(0x378, 0x80);
        bus.Advance(PcMachine.ClockHz / 20);
        var samples = new short[2205];
        bus.ReadSamples(samples);

        samples.All(sample => sample == 0).Should().BeTrue("0x80 is 0 V");
    }

    [Fact]
    public void GamePort_ShouldReportActiveLowButtonsAndRcAxisTimers()
    {
        var bus = (PcBus)Build(new PcHardware(GameJoystick: true)).Machine.Bus;

        bus.JoystickPorts.Should().Be(1);
        bus.In(0x201).Should().Be(0xF0, "buttons released read 1, axes idle");

        bus.SetJoystick(1, JoystickButtons.Fire);
        (bus.In(0x201) & 0x10).Should().Be(0, "fire pulls button 1 (bit 4) to ground");

        bus.SetJoystick(1, JoystickButtons.Right);
        bus.Out(0x201, 0); // zapis startuje timery RC
        (bus.In(0x201) & 0x01).Should().Be(0x01, "the X axis timer runs right after the write");
        bus.Advance(20_000);
        (bus.In(0x201) & 0x01).Should().Be(0, "a full-scale pulse is about 2,5 ms, so 20 000 cycles is enough");
    }

    [Fact]
    public void GamePort_ShouldBeAbsentWithoutCard()
    {
        var bus = (PcBus)Build().Machine.Bus;

        bus.JoystickPorts.Should().Be(0);
        bus.In(0x201).Should().Be(0xFF, "no card decodes 201h");
        bus.GetJoystick(1).Should().Be(JoystickButtons.None);
    }

    [Fact]
    public void SoundCards_ShouldNotAllocateWhileAdvancing()
    {
        // perf: ten sam pomiar dla kart wyłączonych (sam głośniczek) i włączonych; liczby w komentarzu PcBus.
        const long cycles = 10_000_000;
        var off = MeasureAdvance(new PcHardware(), cycles, out var offAllocated);
        var on = MeasureAdvance(new PcHardware(SoundBlaster: true, Covox: true, GameJoystick: true), cycles, out var onAllocated);

        output.WriteLine($"PcBus.Advance {cycles} cycles, cards off: {off.TotalMilliseconds:F1} ms, {offAllocated} B; cards on: {on.TotalMilliseconds:F1} ms, {onAllocated} B");
        offAllocated.Should().BeLessThan(4096, "Advance is a hot path: no allocation per cycle");
        onAllocated.Should().BeLessThan(4096, "Advance is a hot path: no allocation per cycle");
    }

    private static TimeSpan MeasureAdvance(PcHardware hardware, long cycles, out long allocated)
    {
        var bus = (PcBus)Build(hardware).Machine.Bus;
        EnableSpeakerTone(bus, divisor: 1193);
        bus.Out(0x378, 0xC0);
        bus.Advance(1000); // rozgrzewka
        // Best of three: a per-cycle allocation shows in every run, while a one-off (JIT/tiering under a loaded test host) does not.
        allocated = long.MaxValue;
        var best = TimeSpan.MaxValue;
        for (var run = 0; run < 3; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < 100; i++) bus.Advance(cycles / 100);
            watch.Stop();
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            if (watch.Elapsed < best) best = watch.Elapsed;
        }

        return best;
    }
}
