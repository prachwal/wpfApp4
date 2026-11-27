using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Audio;

public static class ChipAudio
{
    public static void Render(IDevice device, SampleClock clock, long cycles, Func<double> output, Action<short> emit, bool average = false)
    {
        ArgumentNullException.ThrowIfNull(device); ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(output); ArgumentNullException.ThrowIfNull(emit);
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (average)
        {
            // Takt po takcie (średnia po próbce), ale granicę próbki liczymy raz na próbkę, a nie dzieleniem w każdym takcie.
            var left = cycles;
            while (left > 0)
            {
                var chunk = Math.Min(left, clock.CyclesToNextSample);
                var total = 0d;
                for (var i = 0L; i < chunk; i++)
                {
                    device.Advance(1);
                    total += output();
                }
                left -= chunk;
                if (clock.Consume(chunk)) emit(ToPcm(total / chunk));
            }
            return;
        }
        var remaining = cycles;
        while (remaining > 0)
        {
            var step = Math.Min(remaining, clock.CyclesToNextSample);
            device.Advance(step);
            remaining -= step;
            if (clock.Consume(step)) emit(ToPcm(output()));
        }
    }
    private static short ToPcm(double value) => (short)Math.Clamp((int)Math.Round(Math.Clamp(value, -1, 1) * short.MaxValue), short.MinValue, short.MaxValue);
}
