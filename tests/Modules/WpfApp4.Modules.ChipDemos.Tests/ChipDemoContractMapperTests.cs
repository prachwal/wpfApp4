using WpfApp4.Emu.ChipDemos;
using WpfApp4.Modules.ChipDemos.Services;

namespace WpfApp4.Modules.ChipDemos.Tests;

public sealed class ChipDemoContractMapperTests
{
    [Fact]
    public void DigitalTrace_ReportsThePeriodInClockCycles()
    {
        // Rising edges every 10 samples; 1 kHz sample rate and 1 kHz clock: one sample is one cycle.
        float[] samples = new float[60];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = i % 10 < 5 ? 0f : 1f;
        }

        WpfApp4.Services.ChipDemoTraceInfo info = ChipDemoContractMapper.Trace(new WaveformTrace("pb7", TraceKind.Digital, 1000, samples), 1000);

        info.PeriodCycles.Should().BeApproximately(10, 0.001);
        info.FrequencyHz.Should().BeNull();
        info.Max.Should().Be(1);
    }

    [Fact]
    public void Describe_ExposesParametersAndScenarios()
    {
        ChipDemo demo = ChipDemoCatalog.CreateAll().Single(item => item.Id == "pit8253.modes");

        WpfApp4.Services.ChipDemoInfo info = ChipDemoContractMapper.Describe(demo);

        info.Family.Should().Be(demo.Family.ToString());
        info.Scenarios.Should().NotBeEmpty();
        info.Capabilities.Should().Contain("Registers");
    }
}
