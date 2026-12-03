using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Services;

namespace WpfApp4.Modules.ChipDemos.Services;

/// <summary>Turns engine objects into the plain records that the page and MCP share.</summary>
public static class ChipDemoContractMapper
{
    public static ChipDemoInfo Describe(ChipDemo demo) => new(
        demo.Id,
        demo.Title,
        demo.Description,
        demo.Chip,
        demo.Group,
        demo.Family.ToString(),
        demo.ClockHz,
        Flags(demo.Capabilities),
        demo.Scenarios.Select(static scenario => new ChipDemoScenarioInfo(scenario.Id, scenario.Title, scenario.Description)).ToArray(),
        demo.Parameters.Select(Describe).ToArray());

    public static ChipDemoParameterInfo Describe(DemoParameter parameter) => new(
        parameter.Key,
        parameter.Label,
        parameter.Kind.ToString(),
        parameter.Min,
        parameter.Max,
        parameter.Step,
        parameter.Default,
        parameter.Unit,
        parameter.Choices is null ? Array.Empty<double>() : parameter.Choices.Select(static choice => choice.Value).ToArray());

    public static ChipDemoVerdictInfo? Verdict(DemoVerdict? verdict) => verdict is null ? null : new(
        verdict.DemoId,
        verdict.ScenarioId,
        verdict.Status.ToString(),
        verdict.PassedCount,
        verdict.FailedCount,
        verdict.ElapsedMs,
        verdict.Error,
        verdict.Checks.Select(static check => new ChipDemoCheckInfo(check.Name, check.Passed, check.Expected, check.Actual, check.Detail)).ToArray());

    public static ChipDemoRegisterInfo Register(RegisterView register) => new(register.Name, register.Offset, register.Hex, register.Text);

    public static ChipDemoLedInfo Led(DemoLed led) => new(led.Name, led.Lit);

    public static ChipDemoEventInfo Event(DemoEvent demoEvent) => new(demoEvent.Cycle, demoEvent.Source, demoEvent.Text);

    /// <summary>Summary of a trace without its samples. A digital trace gets its period in clock cycles, an analog one its frequency.</summary>
    public static ChipDemoTraceInfo Trace(WaveformTrace trace, long clockHz)
    {
        float[] samples = trace.Samples;
        if (samples.Length == 0)
        {
            return new(trace.Name, 0, 0, 0, null, null);
        }

        double min = samples.Min();
        double max = samples.Max();
        double rms = Math.Sqrt(samples.Average(static sample => (double)sample * sample));
        if (trace.Kind == TraceKind.Digital)
        {
            int first = -1;
            int last = -1;
            int edges = 0;
            for (int i = 1; i < samples.Length; i++)
            {
                if (samples[i - 1] < 0.5f && samples[i] >= 0.5f)
                {
                    if (first < 0)
                    {
                        first = i;
                    }

                    last = i;
                    edges++;
                }
            }

            double? periodCycles = edges < 2 ? null : (last - first) / (double)(edges - 1) * clockHz / trace.SampleRateHz;
            return new(trace.Name, min, max, rms, null, periodCycles);
        }

        short[] pcm = new short[samples.Length];
        for (int i = 0; i < pcm.Length; i++)
        {
            pcm[i] = (short)Math.Clamp(samples[i] * 32767f, short.MinValue, short.MaxValue);
        }

        double frequency = AudioAnalysis.ZeroCrossingFrequency(pcm, (int)Math.Round(trace.SampleRateHz));
        return new(trace.Name, min, max, rms, frequency, null);
    }

    private static string[] Flags(DemoCapabilities capabilities)
    {
        List<string> names = [];
        foreach (DemoCapabilities flag in Enum.GetValues<DemoCapabilities>())
        {
            if (flag != DemoCapabilities.None && capabilities.HasFlag(flag))
            {
                names.Add(flag.ToString());
            }
        }

        return names.ToArray();
    }
}
