using System.Text;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Zapis i wczytanie stanu IBM PC (<see cref="PcSaveState"/>): CPU, RAM, PIC, PIT, PPI, DMA, FDC, karta wideo i CRTC.
/// Test wykonuje mały program (pamięć, tryb CGA przez 3D8h, PIT kanał 0, maska PIC, port 80h), zapisuje stan,
/// zmienia maszynę, wczytuje do świeżej maszyny i porównuje migawkę bajt po bajcie. Potem obie maszyny biegną dalej
/// i muszą dać identyczny stan (deterministyczne wznowienie).
/// </summary>
public sealed class PcSaveStateTests
{
    private const string Profile = PcMachine.ProfileName;

    // Program w BIOS-ie od F000:0000 (reset skacze tam z FFF0h):
    // mov ax,1234h; mov [0500h],ax; mov byte [0600h],77h; mov al,5Ah; out 80h,al;
    // mov dx,3D8h; mov al,0Ah; out dx,al; mov al,36h; out 43h,al; mov al,0; out 40h,al; mov al,10h; out 40h,al;
    // mov al,0FEh; out 21h,al; hlt
    private static readonly byte[] Program =
    [
        0xB8, 0x34, 0x12, 0xA3, 0x00, 0x05, 0xC6, 0x06, 0x00, 0x06, 0x77, 0xB0, 0x5A, 0xE6, 0x80,
        0xBA, 0xD8, 0x03, 0xB0, 0x0A, 0xEE, 0xB0, 0x36, 0xE6, 0x43, 0xB0, 0x00, 0xE6, 0x40, 0xB0, 0x10, 0xE6, 0x40,
        0xB0, 0xFE, 0xE6, 0x21, 0xF4,
    ];

    private static BuiltMachine Build(PcHardware? hardware = null, byte[]? bios = null, long clockHz = PcMachine.ClockHz)
    {
        var image = bios ?? BlankBiosWithProgram();
        var profile = new MachineProfile(Profile, "8086", clockHz, [], [], []);
        return PcMachine.Create(profile, image, hardware);
    }

    private static byte[] BlankBiosWithProgram()
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        Program.CopyTo(bios, 0);
        new byte[] { 0xEA, 0x00, 0x00, 0x00, 0xF0 }.CopyTo(bios, 0xFFF0);
        return bios;
    }

    [Fact]
    public void VersionOneXtState_ShouldKeepTheOriginalJsonShape()
    {
        byte[] bytes = PcSaveState.Capture(Profile, 0, Build()).Serialize();
        using JsonDocument json = JsonDocument.Parse(bytes);
        json.RootElement.TryGetProperty("Bus", out _).Should().BeTrue();
        json.RootElement.TryGetProperty("AtBus", out _).Should().BeFalse();

        PcSaveState state = PcSaveState.Deserialize(bytes);
        state.Version.Should().Be(1);
        state.RestoreTo(Build());
    }

    [Fact]
    public void RoundTrip_ShouldRestoreEveryChipByteForByte()
    {
        var original = Build();
        original.Machine.Run(5_000, CancellationToken.None);
        var saved = PcSaveState.Capture(Profile, original.Machine.TotalCpuCycles, original).Serialize();

        // Zmiana maszyny po zapisie: RAM, wideo, licznik PIT i PIC zostają ruszone.
        var bus = (PcBus)original.Machine.Bus;
        bus.Write(0x0500, 0x00);
        bus.Write(0xB8000, (byte)'X');
        original.Machine.Run(200_000, CancellationToken.None);

        var fresh = Build();
        var state = PcSaveState.Deserialize(saved);
        state.RestoreTo(fresh);

        var restoredBus = (PcBus)fresh.Machine.Bus;
        restoredBus.Read(0x0500).Should().Be(0x34);
        restoredBus.Read(0x0501).Should().Be(0x12);
        restoredBus.Read(0x0600).Should().Be(0x77);
        var video = (PcVideo)fresh.Devices["video"];
        video.IsGraphics.Should().BeTrue();
        Assert.IsType<WpfApp4.Emu.Cpu.I8086.Cpu8086>(fresh.Machine.Cpu).AX.Should().Be(0x12FE); // mov al,0FEh at the end of the program

        var again = PcSaveState.Capture(Profile, state.TotalCycles, fresh).Serialize();
        again.Should().Equal(saved, "restoring and capturing again must give the same bytes");
    }

    [Fact]
    public void Resume_AfterRestore_ShouldMatchTheOriginalMachineExactly()
    {
        var original = Build();
        original.Machine.Run(5_000, CancellationToken.None);
        var saved = PcSaveState.Capture(Profile, original.Machine.TotalCpuCycles, original).Serialize();

        var copy = Build();
        PcSaveState.Deserialize(saved).RestoreTo(copy);

        original.Machine.Run(300_000, CancellationToken.None);
        copy.Machine.Run(300_000, CancellationToken.None);

        var a = PcSaveState.Capture(Profile, 0, original).Serialize(); // the cycle counter is kept by the session, not the machine
        var b = PcSaveState.Capture(Profile, 0, copy).Serialize();
        b.Should().Equal(a, "timer, interrupt controller and video must advance the same way from the saved point");
    }

    [Fact]
    public void RoundTrip_WithXtEga_ShouldRestorePlanarMemoryRegistersAndTiming()
    {
        var built = Build(new PcHardware(EgaAdapter: true));
        var bus = (PcBus)built.Machine.Bus;
        bus.Out(0x3C4, 2);
        bus.Out(0x3C5, 0x0F);
        bus.Out(0x3CE, 6);
        bus.Out(0x3CF, 0x05); // graphics mode, A0000h 64 KiB window
        bus.Out(0x3CE, 8);
        bus.Out(0x3CF, 0xFF);
        bus.Out(0x3C0, 0x12);
        bus.Out(0x3C0, 0x2D);
        bus.Write(EgaAdapter.ApertureStart + 123, 0xA5);
        bus.Advance(12_345);

        bus.SaveStateSupported.Should().BeTrue();
        var saved = PcSaveState.Capture(Profile, 12_345, built).Serialize();
        bus.Write(EgaAdapter.ApertureStart + 123, 0x00);
        bus.Out(0x3C5, 0x00);

        var fresh = Build(new PcHardware(EgaAdapter: true));
        PcSaveState.Deserialize(saved).RestoreTo(fresh);
        PcSaveState.Capture(Profile, 12_345, fresh).Serialize().Should().Equal(saved);
        var restored = (PcBus)fresh.Machine.Bus;
        restored.Read(EgaAdapter.ApertureStart + 123).Should().Be(0xA5);
        restored.Out(0x3C4, 2);
        restored.In(0x3C5).Should().Be(0x0F);
        restored.Out(0x3CE, 6);
        restored.In(0x3CF).Should().Be(0x05);
        var noEga = Build();
        var mismatched = () => PcSaveState.Deserialize(saved).RestoreTo(noEga);
        mismatched.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void SaveState_WithAtFdcAndEga_ShouldBeSupported()
    {
        Build(new PcHardware(EgaAdapter: true, AtCompatibleFdc: true)).Devices["bus"]
            .Should().BeOfType<PcBus>().Which.SaveStateSupported.Should().BeTrue();
    }

    [Fact]
    public void RoundTrip_WithXtVga_ShouldRestoreDacPlanarStateAndRaster()
    {
        var hardware = new PcHardware(EgaAdapter: true, VgaAdapter: true);
        var original = Build(hardware);
        var bus = (PcBus)original.Machine.Bus;
        bus.Out(0x3C4, 2); bus.Out(0x3C5, 0x0F);
        bus.Out(0x3C4, 4); bus.Out(0x3C5, 0x0E);
        bus.Out(0x3CE, 5); bus.Out(0x3CF, 0x40);
        bus.Out(0x3CE, 6); bus.Out(0x3CF, 0x05);
        bus.Out(0x3C0, 0x30); bus.Out(0x3C0, 0x41); // attribute mode: direct 256-colour DAC
        bus.Out(0x3D4, 1); bus.Out(0x3D5, 0x4F);
        bus.Out(0x3D4, 7); bus.Out(0x3D5, 0x02);
        bus.Out(0x3D4, 0x12); bus.Out(0x3D5, 0x8F);
        bus.Out(0x3D4, 9); bus.Out(0x3D5, 0x80);
        bus.Out(0x3D4, 0x13); bus.Out(0x3D5, 0x28);
        bus.Write(EgaAdapter.ApertureStart, 0x5A);
        bus.Out(0x3C8, 17);
        bus.Out(0x3C9, 0x11); bus.Out(0x3C9, 0x22); // save during an incomplete DAC RGB triplet
        bus.Advance(17_000);

        var saved = PcSaveState.Capture(Profile, 17_000, original).Serialize();
        var fresh = Build(hardware);
        PcSaveState.Deserialize(saved).RestoreTo(fresh);
        PcSaveState.Capture(Profile, 17_000, fresh).Serialize().Should().Equal(saved);
        var restored = (PcBus)fresh.Machine.Bus;
        restored.Read(EgaAdapter.ApertureStart).Should().Be(0x5A);
        restored.Out(0x3C9, 0x33); // restore must continue the pending DAC component
        restored.Out(0x3C7, 17);
        restored.In(0x3C9).Should().Be(0x11);
        restored.In(0x3C9).Should().Be(0x22);
        restored.In(0x3C9).Should().Be(0x33);
        var vga = (VgaAdapter)restored.Ega!;
        vga.GraphicsWidth.Should().Be(320);
        vga.GraphicsHeight.Should().Be(200);
        var pixels = new byte[vga.GraphicsWidth * vga.GraphicsHeight];
        vga.CopyGraphicsFrameTo(pixels);
        pixels[0].Should().Be(0x5A);

        var plainEga = Build(new PcHardware(EgaAdapter: true));
        var adapterMismatch = () => PcSaveState.Deserialize(saved).RestoreTo(plainEga);
        adapterMismatch.Should().Throw<InvalidDataException>();
        Build(hardware with { AtCompatibleFdc = true }).Devices["bus"]
            .Should().BeOfType<PcBus>().Which.SaveStateSupported.Should().BeTrue();
        Build(hardware, clockHz: 8_000_000).Devices["bus"]
            .Should().BeOfType<PcBus>().Which.SaveStateSupported.Should().BeTrue();
    }

    [Fact]
    public void RoundTrip_WithCovox_ShouldRestoreDacIntegrationAndClearBufferedAudio()
    {
        var hardware = new PcHardware(Covox: true);
        var original = Build(hardware);
        var bus = (PcBus)original.Machine.Bus;
        bus.Out(PcBus.Lpt1DataPort, 0xD0);
        bus.Advance(1_234);
        bus.Out(PcBus.Lpt1DataPort, 0x30);
        bus.Advance(9_876);
        var saved = PcSaveState.Capture(Profile, 11_110, original).Serialize();

        var state = PcSaveState.Deserialize(saved);
        var changed = Build(hardware);
        ((PcBus)changed.Machine.Bus).Covox!.Write(0xFF);
        state.RestoreTo(changed);
        var restored = (PcBus)changed.Machine.Bus;
        restored.Covox!.LastValue.Should().Be(0x30);
        restored.Covox.Writes.Should().Be(2);
        restored.Covox.AudioStats.Buffered.Should().Be(0);
        restored.In(PcBus.Lpt1DataPort).Should().Be(0x30);

        bus.Covox!.RestoreState(state.Bus!.Covox!);
        bus.Advance(25_000);
        restored.Advance(25_000);
        short[] originalSamples = new short[256];
        short[] restoredSamples = new short[256];
        bus.Covox.ReadSamples(originalSamples);
        restored.Covox.ReadSamples(restoredSamples);
        restoredSamples.Should().Equal(originalSamples);

        var noCovox = Build();
        var mismatch = () => state.RestoreTo(noCovox);
        mismatch.Should().Throw<InvalidDataException>();
        var differentPort = Build(new PcHardware(Covox: true, Lpt1Jumpers: new PcPortConfig(0x278, 7)));
        var portMismatch = () => state.RestoreTo(differentPort);
        portMismatch.Should().Throw<InvalidDataException>();
        var differentClockState = state with { Bus = state.Bus! with { Covox = state.Bus!.Covox! with { ClockHz = PcMachine.ClockHz - 1 } } };
        var clockMismatch = () => differentClockState.RestoreTo(Build(hardware));
        clockMismatch.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void RoundTrip_WithLptPrinterCapture_ShouldRestorePreviewAndPortWithoutFileOutput()
    {
        var hardware = new PcHardware(LptPrinter: true);
        var original = Build(hardware);
        var originalBus = (PcBus)original.Machine.Bus;
        originalBus.LptPrinter!.CaptureBuffer = new PrintCapture(16);
        originalBus.Out(PcBus.Lpt1DataPort, (byte)'A');
        originalBus.Out(PcBus.Lpt1DataPort + 2, 0x0D);
        originalBus.Out(PcBus.Lpt1DataPort + 2, 0x0C);
        var saved = PcSaveState.Capture(Profile, 0, original);

        originalBus.Out(PcBus.Lpt1DataPort, (byte)'B');
        originalBus.Out(PcBus.Lpt1DataPort + 2, 0x0D);
        originalBus.Out(PcBus.Lpt1DataPort + 2, 0x0C);
        originalBus.LptPrinter.CaptureBuffer.ToArray().Should().Equal((byte)'A', (byte)'B');

        var restored = Build(hardware);
        var restoredBus = (PcBus)restored.Machine.Bus;
        restoredBus.LptPrinter!.CaptureBuffer = new PrintCapture(16);
        saved.RestoreTo(restored);
        restoredBus.In(PcBus.Lpt1DataPort).Should().Be((byte)'A');
        restoredBus.In(PcBus.Lpt1DataPort + 2).Should().Be(0xEC);
        restoredBus.LptPrinter.CaptureBuffer!.ToArray().Should().Equal((byte)'A');
        restoredBus.Out(PcBus.Lpt1DataPort, (byte)'B');
        restoredBus.Out(PcBus.Lpt1DataPort + 2, 0x0D);
        restoredBus.Out(PcBus.Lpt1DataPort + 2, 0x0C);
        restoredBus.LptPrinter.CaptureBuffer.ToArray().Should().Equal((byte)'A', (byte)'B');

        var noCapture = Build(hardware);
        Action captureMismatch = () => saved.RestoreTo(noCapture);
        captureMismatch.Should().Throw<InvalidDataException>();
        var fileOutput = Build(hardware);
        var printer = ((PcBus)fileOutput.Machine.Bus).LptPrinter!;
        printer.CaptureBuffer = new PrintCapture(16);
        printer.SetOutputPath(Path.Combine(Path.GetTempPath(), $"lpt-{Guid.NewGuid():N}.prn"));
        ((PcBus)fileOutput.Machine.Bus).SaveStateSupported.Should().BeTrue();
        saved.RestoreTo(fileOutput);
        printer.OutputPath.Should().BeNull();
        printer.CaptureBuffer!.ToArray().Should().Equal((byte)'A');
    }

    [Fact]
    public void RoundTrip_WithXt8087_ShouldRestoreStackControlStatusAndBusyTiming()
    {
        var hardware = new PcHardware(Coprocessor: true);
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        new byte[] { 0xD9, 0xE8, 0xD9, 0xE8, 0xF4 }.CopyTo(bios, 0); // FLD1, FLD1, HLT
        new byte[] { 0xEA, 0x00, 0x00, 0x00, 0xF0 }.CopyTo(bios, 0xFFF0);
        var original = Build(hardware, bios);
        var cpu = (WpfApp4.Emu.Cpu.I8086.Cpu8086)original.Machine.Cpu;
        cpu.Step(); // reset vector far-jumps to F000:0000
        cpu.Step(); // FLD1 leaves the 8087 busy until a later ESC/WAIT

        var saved = PcSaveState.Capture(Profile, cpu.TotalCycles, original);
        saved.Bus!.Fpu.Should().NotBeNull();
        saved.Bus.Fpu!.BusyCycles.Should().BeGreaterThan(0);
        saved.Bus.Fpu.State.Top.Should().Be(7);
        saved.Bus.Fpu.State.SlotOccupied[7].Should().BeTrue();
        saved.Bus.Fpu.State.Stack[7].Should().Be(1.0);

        saved.Bus!.Fpu!.State.ControlWord = 0x0B7F;
        saved.Bus.Fpu.State.StatusWord = 0x7F00;
        byte[] serialized = saved.Serialize();
        var roundTrip = PcSaveState.Deserialize(serialized);
        roundTrip.RestoreTo(original);
        var resumed = Build(hardware, bios);
        roundTrip.RestoreTo(resumed);
        ((PcBus)resumed.Machine.Bus).SaveStateSupported.Should().BeTrue();
        ((WpfApp4.Emu.Cpu.I8086.Cpu8086)resumed.Machine.Cpu).Step();
        cpu.Step();
        PcSaveState.Capture(Profile, 0, resumed).Serialize()
            .Should().Equal(PcSaveState.Capture(Profile, 0, original).Serialize());

        var noFpu = Build(bios: bios);
        var missingFpu = () => roundTrip.RestoreTo(noFpu);
        missingFpu.Should().Throw<InvalidDataException>();
        Build(new PcHardware(Coprocessor: true, AtCompatibleFdc: true), bios).Devices["bus"]
            .Should().BeOfType<PcBus>().Which.SaveStateSupported.Should().BeTrue();
    }

    [Fact]
    public void RoundTrip_WithStandaloneAdLib_ShouldRestoreYm3812AndClearQueuedPcm()
    {
        var hardware = new PcHardware(AdLib: true);
        var original = Build(hardware);
        var bus = (PcBus)original.Machine.Bus;
        void WriteRegister(byte register, byte value)
        {
            bus.Out(0x388, register);
            bus.Out(0x389, value);
        }

        WriteRegister(0x01, 0x20);
        WriteRegister(0x20, 0x01);
        WriteRegister(0x23, 0x01);
        WriteRegister(0x40, 0x00);
        WriteRegister(0x43, 0x00);
        WriteRegister(0x60, 0xF0);
        WriteRegister(0x63, 0xF0);
        WriteRegister(0x80, 0x07);
        WriteRegister(0x83, 0x07);
        WriteRegister(0xA0, 0x98);
        WriteRegister(0xB0, 0x31);
        WriteRegister(0x02, 0xFF);
        WriteRegister(0x04, 0x01);
        bus.Advance(4_000);
        bus.AdLib!.AudioStats.Buffered.Should().BeGreaterThan(0);
        (bus.In(0x388) & 0x40).Should().Be(0x40);

        var state = PcSaveState.Capture(Profile, 4_000, original);
        state.Bus!.AdLib.Should().NotBeNull();
        state.RestoreTo(original); // Clear queued PCM while retaining chip and resampler state.
        var restoredOriginal = (PcBus)original.Machine.Bus;
        restoredOriginal.AdLib!.AudioStats.Buffered.Should().Be(0);
        var restored = Build(hardware);
        state.RestoreTo(restored);
        var restoredBus = (PcBus)restored.Machine.Bus;
        restoredBus.AdLib!.AudioStats.Buffered.Should().Be(0);
        (restoredBus.In(0x388) & 0x40).Should().Be(0x40);

        restoredOriginal.Advance(20_000);
        restoredBus.Advance(20_000);
        short[] originalSamples = new short[256];
        short[] restoredSamples = new short[256];
        restoredOriginal.AdLib.ReadSamples(originalSamples);
        restoredBus.AdLib.ReadSamples(restoredSamples);
        restoredSamples.Should().Equal(originalSamples);
        originalSamples.Should().Contain(static sample => sample != 0);

        var noAdLib = Build();
        var adapterMismatch = () => state.RestoreTo(noAdLib);
        adapterMismatch.Should().Throw<InvalidDataException>();
        var badClock = state with { Bus = state.Bus! with { AdLib = state.Bus.AdLib! with { ClockHz = PcMachine.ClockHz - 1 } } };
        var clockMismatch = () => badClock.RestoreTo(Build(hardware));
        clockMismatch.Should().Throw<InvalidDataException>();
        Build(new PcHardware(SoundBlaster: true)).Devices["bus"]
            .Should().BeOfType<PcBus>().Which.SaveStateSupported.Should().BeTrue();
        Build(hardware, clockHz: 8_000_000).Devices["bus"]
            .Should().BeOfType<PcBus>().Which.SaveStateSupported.Should().BeTrue();
    }

    [Fact]
    public void RoundTrip_WithSoundBlasterPlayback_ShouldRestoreDmaIrqDspAndAudioState()
    {
        var hardware = new PcHardware(SoundBlaster: true);
        var original = Build(hardware);
        var bus = (PcBus)original.Machine.Bus;
        for (var i = 0; i < 4; i++) bus.Write((uint)(0x2000 + i), (byte)(0x40 + i * 32));
        bus.Out(0x0A, 0x05); // mask DMA channel 1 while programming
        bus.Out(0x0B, 0x49); // single transfer, memory to DSP, channel 1
        bus.Out(0x0C, 0);
        bus.Out(0x02, 0x00);
        bus.Out(0x02, 0x20);
        bus.Out(0x83, 0);
        bus.Out(0x0C, 0);
        bus.Out(0x03, 3); // four bytes
        bus.Out(0x03, 0);
        bus.Out(0x0A, 0x01); // unmask DMA channel 1
        void DspWrite(byte value)
        {
            bus.Out(0x22C, value);
            bus.Advance(500);
        }
        DspWrite(0x14);
        DspWrite(3);
        DspWrite(0);
        bus.SoundBlaster!.DmaActive.Should().BeTrue();
        bus.Advance(500); // consume one byte; leave DMA transfer active in the saved state
        bus.SoundBlaster.DmaActive.Should().BeTrue();

        var saved = PcSaveState.Capture(Profile, 0, original);
        var changed = Build(hardware);
        saved.RestoreTo(changed);
        var restored = (PcBus)changed.Machine.Bus;
        restored.SoundBlaster!.DmaActive.Should().BeTrue();
        restored.SoundBlaster.AudioStats.Buffered.Should().Be(0);
        restored.SoundBlaster.FmAudioStats.Buffered.Should().Be(0);

        bus = (PcBus)original.Machine.Bus;
        saved.RestoreTo(original);
        bus.Advance(2_000);
        restored.Advance(2_000);
        bus.SoundBlaster!.DmaActive.Should().BeFalse();
        restored.SoundBlaster!.DmaActive.Should().BeFalse();
        bus.SoundBlaster.Blocks.Should().Be(1);
        restored.SoundBlaster.Blocks.Should().Be(1);
        bus.SoundBlaster.IrqPending.Should().BeTrue();
        restored.SoundBlaster.IrqPending.Should().BeTrue();
        PcSaveState.Capture(Profile, 0, changed).Serialize()
            .Should().Equal(PcSaveState.Capture(Profile, 0, original).Serialize());

        var noCard = Build();
        var missingCard = () => saved.RestoreTo(noCard);
        missingCard.Should().Throw<InvalidDataException>();
        var differentJumpers = Build(new PcHardware(SoundBlaster: true, SoundBlasterJumpers: new SoundBlasterConfig(0x240, 5, 3)));
        var configMismatch = () => saved.RestoreTo(differentJumpers);
        configMismatch.Should().Throw<InvalidDataException>();
        Build(hardware, clockHz: 8_000_000).Devices["bus"]
            .Should().BeOfType<PcBus>().Which.SaveStateSupported.Should().BeTrue();
        var pendingHostInput = Build(hardware);
        ((PcBus)pendingHostInput.Machine.Bus).SoundBlaster!.WriteInputSamples([12_000]);
        ((PcBus)pendingHostInput.Machine.Bus).SaveStateSupported.Should().BeTrue();
        PcSaveState.Capture(Profile, 0, pendingHostInput).Bus!.SoundBlaster!.InputPcm.Should().Equal((short)12_000);
    }

    [Fact]
    public void RoundTrip_WithXtIde_ShouldRestoreAtaRegisters()
    {
        var original = Build(new PcHardware(XtIde: true));
        var bus = (PcBus)original.Machine.Bus;
        bus.Out(0x302, 0x05);
        bus.Out(0x30A, 0x17);
        bus.Out(0x304, 0x23);
        bus.Out(0x30C, 0x01);
        bus.Out(0x306, 0x4A);

        var saved = PcSaveState.Capture(Profile, 0, original).Serialize();
        var fresh = Build(new PcHardware(XtIde: true));
        PcSaveState.Deserialize(saved).RestoreTo(fresh);

        var restored = (PcBus)fresh.Machine.Bus;
        restored.In(0x302).Should().Be(0x05);
        restored.In(0x30A).Should().Be(0x17);
        restored.In(0x304).Should().Be(0x23);
        restored.In(0x30C).Should().Be(0x01);
        restored.In(0x306).Should().Be(0x4A);
        PcSaveState.Capture(Profile, 0, fresh).Serialize().Should().Equal(saved);
    }

    [Fact]
    public void RoundTrip_WithXtIdeReadInProgress_ShouldResumeSectorTransfer()
    {
        string diskPath = Path.Combine(Path.GetTempPath(), $"xtide-state-{Guid.NewGuid():N}.img");
        string copyPath = Path.Combine(Path.GetTempPath(), $"xtide-state-copy-{Guid.NewGuid():N}.img");
        byte[] sector = new byte[1_032_192];
        for (int i = 0; i < 512; i++) sector[i] = (byte)i;
        File.WriteAllBytes(diskPath, sector);
        File.WriteAllBytes(copyPath, sector);
        HardDrive? originalDrive = null;
        HardDrive? wrongDiskDrive = null;
        HardDrive? freshDrive = null;
        try
        {
            var original = Build(new PcHardware(XtIde: true));
            var originalBus = (PcBus)original.Machine.Bus;
            originalDrive = originalBus.XtIde!.Drive;
            originalBus.XtIde!.Drive.Insert(diskPath, writable: true);
            originalBus.XtIde.ApplyPendingMedia();
            originalBus.Out(0x302, 1);
            originalBus.Out(0x306, 0x40);
            originalBus.Out(0x30A, 0);
            originalBus.Out(0x304, 0);
            originalBus.Out(0x30C, 0);
            originalBus.Out(0x30E, 0x20);
            originalBus.In(0x300).Should().Be(0);
            originalBus.In(0x301).Should().Be(1);
            var saved = PcSaveState.Capture(Profile, 0, original).Serialize();
            originalBus.XtIde.Drive.Eject();

            var wrongDisk = Build(new PcHardware(XtIde: true));
            var wrongDiskBus = (PcBus)wrongDisk.Machine.Bus;
            wrongDiskDrive = wrongDiskBus.XtIde!.Drive;
            wrongDiskBus.XtIde!.Drive.Insert(copyPath, writable: true);
            wrongDiskBus.XtIde.ApplyPendingMedia();
            Action mismatch = () => PcSaveState.Deserialize(saved).RestoreTo(wrongDisk);
            mismatch.Should().Throw<InvalidDataException>();
            wrongDiskBus.XtIde.Drive.Eject();

            var fresh = Build(new PcHardware(XtIde: true));
            var freshBus = (PcBus)fresh.Machine.Bus;
            freshDrive = freshBus.XtIde!.Drive;
            freshBus.XtIde!.Drive.Insert(diskPath, writable: true);
            freshBus.XtIde.ApplyPendingMedia();
            PcSaveState.Deserialize(saved).RestoreTo(fresh);

            freshBus.In(0x300).Should().Be(2);
            freshBus.In(0x301).Should().Be(3);
            freshBus.In(0x300).Should().Be(4);
            freshBus.In(0x301).Should().Be(5);
            freshBus.XtIde.Drive.Eject();
        }
        finally
        {
            originalDrive?.Eject();
            wrongDiskDrive?.Eject();
            freshDrive?.Eject();
            File.Delete(diskPath);
            File.Delete(copyPath);
        }
    }

    [Fact]
    public void RoundTrip_WithGamePort_ShouldRestoreAxesButtonsAndRcTimers()
    {
        PcHardware hardware = new(GameJoystick: true);
        var original = Build(hardware);
        var originalBus = (PcBus)original.Machine.Bus;
        originalBus.SetJoystick(1, JoystickButtons.Right | JoystickButtons.Fire);
        originalBus.Out(0x201, 0);
        originalBus.Advance(500);
        byte portBeforeSave = originalBus.In(0x201);
        var saved = PcSaveState.Capture(Profile, 0, original).Serialize();

        var noGamePort = Build();
        Action mismatch = () => PcSaveState.Deserialize(saved).RestoreTo(noGamePort);
        mismatch.Should().Throw<InvalidDataException>();

        originalBus.Advance(20_000);
        originalBus.SetJoystick(1, JoystickButtons.None);
        var fresh = Build(hardware);
        PcSaveState.Deserialize(saved).RestoreTo(fresh);

        var restoredBus = (PcBus)fresh.Machine.Bus;
        restoredBus.In(0x201).Should().Be(portBeforeSave);
        restoredBus.GetJoystick(1).Should().Be(JoystickButtons.Right | JoystickButtons.Fire);
        PcSaveState.Capture(Profile, 0, fresh).Serialize().Should().Equal(saved);
    }

    [Fact]
    public void RoundTrip_WithMcgaAtEightMegahertz_ShouldRestoreVramDacTimingAndInterruptState()
    {
        PcHardware hardware = new(McgaAdapter: true, AtCompatibleFdc: true, Floppy35720: true);
        var original = Build(hardware, clockHz: 8_000_000);
        var bus = (PcBus)original.Machine.Bus;
        McgaAdapter mcga = bus.Mcga!;
        bus.Write(McgaAdapter.GraphicsStart + 123, 0xA5);
        bus.Write(McgaAdapter.TextStart + 4, 0x41);
        bus.Out(0x3D4, 0x10);
        bus.Out(0x3D5, 0x19);
        bus.Out(0x3DD, 0x04);
        bus.Out(0x3C8, 42);
        bus.Out(0x3C9, 0x11);
        bus.Out(0x3C9, 0x22); // Preserve an in-progress RGB triplet.
        bus.Out(0x3D4, 0x11);
        bus.Out(0x3D5, 0x10); // Latch vertical retrace; enable IRQ2.
        bus.Advance(200_000);
        mcga.IrqLatch.Should().BeTrue();

        var saved = PcSaveState.Capture(Profile, 200_000, original).Serialize();
        var wrongAdapter = Build();
        Action missingMcga = () => PcSaveState.Deserialize(saved).RestoreTo(wrongAdapter);
        missingMcga.Should().Throw<InvalidDataException>();
        var wrongClock = Build(hardware, clockHz: PcMachine.ClockHz);
        Action mismatchedClock = () => PcSaveState.Deserialize(saved).RestoreTo(wrongClock);
        mismatchedClock.Should().Throw<InvalidDataException>();

        bus.Write(McgaAdapter.GraphicsStart + 123, 0x00);
        bus.Out(0x3C9, 0x33);
        bus.Out(0x3D4, 0x10);
        bus.Out(0x3D5, 0x00);
        var fresh = Build(hardware, clockHz: 8_000_000);
        PcSaveState.Deserialize(saved).RestoreTo(fresh);

        var restoredBus = (PcBus)fresh.Machine.Bus;
        restoredBus.Read(McgaAdapter.GraphicsStart + 123).Should().Be(0xA5);
        restoredBus.Read(McgaAdapter.TextStart + 4).Should().Be(0x41);
        restoredBus.Mcga!.Register(0x10).Should().Be(0x19);
        restoredBus.Mcga.ExtendedModeControl.Should().Be(0x04);
        restoredBus.Mcga.IrqLatch.Should().BeTrue();
        PcSaveState.Capture(Profile, 200_000, fresh).Serialize().Should().Equal(saved);
        restoredBus.Out(0x3C9, 0x33); // Resume the partially written DAC triplet.
        restoredBus.Out(0x3C7, 42);
        restoredBus.In(0x3C9).Should().Be(0x11);
        restoredBus.In(0x3C9).Should().Be(0x22);
        restoredBus.In(0x3C9).Should().Be(0x33);
    }

    [Fact]
    public void Restore_IntoADifferentVideoCard_ShouldBeRejected()
    {
        var cga = Build();
        cga.Machine.Run(1_000, CancellationToken.None);
        var saved = PcSaveState.Capture(Profile, cga.Machine.TotalCpuCycles, cga).Serialize();

        var mda = Build(new PcHardware(MdaAdapter: true));
        var act = () => PcSaveState.Deserialize(saved).RestoreTo(mda);
        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Deserialize_ShouldRejectDamagedJson()
    {
        var act = () => PcSaveState.Deserialize("{not json"u8.ToArray());

        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Deserialize_ShouldRejectAnotherVersion()
    {
        var built = Build();
        var saved = Encoding.UTF8.GetString(PcSaveState.Capture(Profile, 0, built).Serialize());
        var wrongVersion = Encoding.UTF8.GetBytes(saved.Replace("\"Version\":1,", "\"Version\":2,", StringComparison.Ordinal));

        var act = () => PcSaveState.Deserialize(wrongVersion);
        act.Should().Throw<InvalidDataException>();
    }
}

/// <summary>Ten sam zapis/wczytanie na prawdziwym GLaBIOS (z lokalnego roms/, pomijane bez pliku): POST, przerwania zegara i ekran.</summary>
public sealed class PcSaveStateRealBiosTests
{
    private const string GlaBios = "ibm-pc-5150-glabios.rom";

    [LocalRomFact(GlaBios)]
    public void RealBios_RoundTripDuringPost_ShouldResumeIdentically()
    {
        var image = File.ReadAllBytes(LocalRoms.Find(GlaBios)!);
        var profile = new WpfApp4.Emu.Runtime.Profiles.MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var original = PcMachine.Create(profile, image);
        original.Machine.Run(20_000_000, CancellationToken.None);
        var saved = PcSaveState.Capture(PcMachine.ProfileName, 0, original).Serialize();

        var copy = PcMachine.Create(profile, image);
        PcSaveState.Deserialize(saved).RestoreTo(copy);
        PcSaveState.Capture(PcMachine.ProfileName, 0, copy).Serialize().Should().Equal(saved);

        original.Machine.Run(20_000_000, CancellationToken.None);
        copy.Machine.Run(20_000_000, CancellationToken.None);
        PcSaveState.Capture(PcMachine.ProfileName, 0, copy).Serialize()
            .Should().Equal(PcSaveState.Capture(PcMachine.ProfileName, 0, original).Serialize());
        ((PcVideo)copy.Devices["video"]).TextCells.ToArray().Should().Equal(((PcVideo)original.Devices["video"]).TextCells.ToArray());
    }
}
