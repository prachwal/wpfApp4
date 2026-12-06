using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Sound Blaster 2.0 ADC recording tests: 20h direct ADC read, 24h single-cycle DMA ADC, and 2Ch auto-init DMA ADC.</summary>
public sealed class SoundBlasterRecordingTests
{
    private const int SoundBlasterBase = 0x220;
    private static readonly MachineProfile AtProfile = new(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);

    private static AtBus CreateAtBus() => Assert.IsType<AtBus>(PcAtMachine.Create(
        AtProfile,
        bios: null,
        hardware: PcAtHardware.Default with
        {
            SoundBlaster = true,
            CmosDirectory = AtTestSupport.TempCmosDirectory()
        }).Machine.Bus);

    private static void DspReset(AtBus bus)
    {
        bus.Out(SoundBlasterBase + 6, 1);
        bus.Out(SoundBlasterBase + 6, 0);
        bus.In(SoundBlasterBase + 0xA).Should().Be(0xAA);
    }

    private static void DspWrite(AtBus bus, byte value)
    {
        bus.Out(SoundBlasterBase + 0xC, value);
        bus.Advance(500);
    }

    private static void SetupDmaChannel1(AtBus bus, uint address, int length, bool autoInit)
    {
        bus.Out(0x0A, 0x05); // mask channel 1 while programming
        bus.Out(0x0B, (byte)(autoInit ? 0x55 : 0x45)); // single mode, increment, write-to-memory, channel 1
        bus.Out(0x0C, 0x00); // reset byte pointer flip-flop
        bus.Out(0x02, (byte)(address & 0xFF));
        bus.Out(0x02, (byte)((address >> 8) & 0xFF));
        bus.Out(0x83, (byte)((address >> 16) & 0xFF));
        bus.Out(0x0C, 0x00);
        int count = length - 1;
        bus.Out(0x03, (byte)(count & 0xFF));
        bus.Out(0x03, (byte)((count >> 8) & 0xFF));
        bus.Out(0x0A, 0x01); // unmask channel 1
    }

    [Fact]
    public void DirectAdcRead_20h_ReturnsExpectedUnsigned8BitSample()
    {
        AtBus bus = CreateAtBus();
        DspReset(bus);

        // 16384 >> 8 = 64 -> 64 + 128 = 192 (0xC0)
        bus.SoundBlaster!.WriteInputSamples([16_384]);
        DspWrite(bus, 0x20);

        byte sample = bus.In(SoundBlasterBase + 0xA);
        sample.Should().Be(0xC0);

        // -16384 >> 8 = -64 -> -64 + 128 = 64 (0x40)
        bus.SoundBlaster.WriteInputSamples([-16_384]);
        DspWrite(bus, 0x20);

        bus.In(SoundBlasterBase + 0xA).Should().Be(0x40);
    }

    [Fact]
    public void SingleCycleDmaAdc_24h_WritesRecordedSamplesToRamAndRaisesIrq()
    {
        AtBus bus = CreateAtBus();
        DspReset(bus);

        const uint bufferAddress = 0x2000;
        SetupDmaChannel1(bus, bufferAddress, length: 4, autoInit: false);

        // 44,100 Hz sample rate (time constant 0xEA -> clamped to 44,100 Hz, 1:1 with host input)
        DspWrite(bus, 0x40);
        DspWrite(bus, 0xEA);

        bus.SoundBlaster!.WriteInputSamples([16_384, -16_384, 32_512, -32_768]);

        DspWrite(bus, 0x24);
        DspWrite(bus, 0x03); // length - 1 low byte (4 samples)
        DspWrite(bus, 0x00); // length - 1 high byte

        bus.Advance(5_000);

        bus.SoundBlaster.Blocks.Should().Be(1);
        bus.SoundBlaster.IrqPending.Should().BeTrue();
        bus.SoundBlaster.DmaActive.Should().BeFalse();
        (bus.InterruptController.Master.RequestRegister & 0x80).Should().NotBe(0);

        bus.Read(bufferAddress + 0).Should().Be(0xC0);
        bus.Read(bufferAddress + 1).Should().Be(0x40);
        bus.Read(bufferAddress + 2).Should().Be(0xFF);
        bus.Read(bufferAddress + 3).Should().Be(0x00);
    }

    [Fact]
    public void AutoInitDmaAdc_2Ch_ContinuesAcrossBlockBoundariesAndRaisesIrqPerBlock()
    {
        AtBus bus = CreateAtBus();
        DspReset(bus);

        const uint bufferAddress = 0x3000;
        SetupDmaChannel1(bus, bufferAddress, length: 8, autoInit: true);

        DspWrite(bus, 0x40);
        DspWrite(bus, 0xEA); // 44,100 Hz

        bus.SoundBlaster!.WriteInputSamples([16_384, 16_384, 16_384, 16_384, -16_384, -16_384, -16_384, -16_384]);

        DspWrite(bus, 0x48); // set auto-init DMA block size = 4
        DspWrite(bus, 0x03);
        DspWrite(bus, 0x00);

        DspWrite(bus, 0x2C); // start auto-init 8-bit DMA ADC

        // Advance until the first 4-sample block finishes
        for (int i = 0; i < 20 && bus.SoundBlaster.Blocks < 1; i++)
        {
            bus.Advance(100);
        }

        bus.SoundBlaster.Blocks.Should().Be(1);
        bus.SoundBlaster.IrqPending.Should().BeTrue();
        bus.SoundBlaster.DmaActive.Should().BeTrue();

        // Acknowledge IRQ 7 via port 22Eh before the second block finishes
        _ = bus.In(SoundBlasterBase + 0xE);
        bus.SoundBlaster.IrqPending.Should().BeFalse();

        // Advance until the second 4-sample block finishes
        for (int i = 0; i < 20 && bus.SoundBlaster.Blocks < 2; i++)
        {
            bus.Advance(100);
        }

        bus.SoundBlaster.Blocks.Should().Be(2);
        bus.SoundBlaster.IrqPending.Should().BeTrue();
        bus.SoundBlaster.DmaActive.Should().BeTrue();

        for (uint i = 0; i < 4; i++)
        {
            bus.Read(bufferAddress + i).Should().Be(0xC0);
        }

        for (uint i = 4; i < 8; i++)
        {
            bus.Read(bufferAddress + i).Should().Be(0x40);
        }
    }

    [Fact]
    public void OutputLoopback_DmaAndDirectAdc_RecordDacOutput()
    {
        AtBus bus = CreateAtBus();
        DspReset(bus);
        bus.SoundBlaster!.InputSource = SoundBlasterInputSource.OutputLoopback;

        const uint bufferAddress = 0x4000;
        SetupDmaChannel1(bus, bufferAddress, length: 4, autoInit: false);

        DspWrite(bus, 0x40);
        DspWrite(bus, 0xEA); // 44,100 Hz

        // Direct DAC 0xC0 (+16,384)
        DspWrite(bus, 0x10);
        DspWrite(bus, 0xC0);

        // Direct ADC 20h reads loopback output
        DspWrite(bus, 0x20);
        bus.In(SoundBlasterBase + 0xA).Should().Be(0xC0);

        // Start single-cycle DMA ADC recording
        DspWrite(bus, 0x24);
        DspWrite(bus, 0x03);
        DspWrite(bus, 0x00);

        bus.Advance(5_000);

        bus.SoundBlaster.Blocks.Should().Be(1);
        for (uint i = 0; i < 4; i++)
        {
            bus.Read(bufferAddress + i).Should().Be(0xC0);
        }
    }

    [Fact]
    public void CombinedInputSource_MixesHostInputAndOutputLoopbackWithClamping()
    {
        AtBus bus = CreateAtBus();
        DspReset(bus);
        bus.SoundBlaster!.InputSource = SoundBlasterInputSource.Combined;

        const uint bufferAddress = 0x5000;
        SetupDmaChannel1(bus, bufferAddress, length: 4, autoInit: false);

        DspWrite(bus, 0x40);
        DspWrite(bus, 0xEA); // 44,100 Hz

        // Direct DAC 0xA0 (+8,192)
        DspWrite(bus, 0x10);
        DspWrite(bus, 0xA0);

        // Host input samples: +8192 (+8192 = +16384 -> 0xC0), +28000 (+8192 -> clamped +32767 -> 0xFF),
        // -28000 (+8192 = -19808 -> (-19808 >> 8) + 128 = 50 = 0x32), 0 (+8192 -> 0xA0)
        bus.SoundBlaster.WriteInputSamples([8_192, 28_000, -28_000, 0]);

        DspWrite(bus, 0x24);
        DspWrite(bus, 0x03);
        DspWrite(bus, 0x00);

        bus.Advance(5_000);

        bus.SoundBlaster.Blocks.Should().Be(1);
        bus.Read(bufferAddress + 0).Should().Be(0xC0);
        bus.Read(bufferAddress + 1).Should().Be(0xFF);
        bus.Read(bufferAddress + 2).Should().Be(0x32);
        bus.Read(bufferAddress + 3).Should().Be(0xA0);
    }

    [Fact]
    public void OutputLoopback_ReadSamplesFeedsLoopbackRingForDmaRecording()
    {
        AtBus bus = CreateAtBus();
        DspReset(bus);

        // Play direct DAC 0xE0 (+24,576), drain setup silence, then generate & read active output
        DspWrite(bus, 0x40);
        DspWrite(bus, 0xEA); // 44,100 Hz
        DspWrite(bus, 0x10);
        DspWrite(bus, 0xE0);
        bus.Advance(4_000);
        _ = bus.SoundBlaster!.ReadSamples(new short[256]);

        bus.SoundBlaster.InputSource = SoundBlasterInputSource.OutputLoopback;
        bus.Advance(4_000);
        short[] outputBuffer = new short[16];
        int read = bus.SoundBlaster.ReadSamples(outputBuffer);
        read.Should().Be(16);

        const uint bufferAddress = 0x6000;
        SetupDmaChannel1(bus, bufferAddress, length: 4, autoInit: false);
        DspWrite(bus, 0x24);
        DspWrite(bus, 0x03);
        DspWrite(bus, 0x00);
        bus.Advance(5_000);

        bus.SoundBlaster.Blocks.Should().Be(1);
        for (uint i = 0; i < 4; i++)
        {
            bus.Read(bufferAddress + i).Should().BeGreaterThan(0x80);
        }
    }
}
