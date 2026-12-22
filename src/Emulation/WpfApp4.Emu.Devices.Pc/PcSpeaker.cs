using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>
/// Głośniczek IBM PC: wyjście timera 2 (8253) bramkowane bitami portu B układu 8255 (bit 0 = bramka timera, bit 1 = dane głośniczka).
/// Stan częstotliwości służy do prezentacji tonu. Tor PCM korzysta bezpośrednio z wyjścia PIT i bitu danych.
/// </summary>
public sealed class PcSpeaker(Pit8253 pit, Ppi8255 ppi) : IDevice, ISpeakerSource
{
    /// <summary>Zegar wejściowy PIT w PC (14,31818 MHz / 12).</summary>
    public const double PitClockHz = 1_193_181.8;
    private const double MinAudibleHz = 20, MaxAudibleHz = 20_000;

    public string Name => "PC speaker";

    internal bool DataEnabled => (ppi.PortB & 2) != 0;
    internal bool TimerOutput => pit.Channel2Output;

    public SpeakerState State
    {
        get
        {
            // Dźwięk tylko gdy bramka timera i dane głośniczka są włączone, a kanał 2 liczy w trybie okresowym (2 lub 3).
            if ((ppi.PortB & 0x03) != 0x03 || !pit.Channel2Running || pit.Channel2Mode is not (2 or 3))
                return new SpeakerState(false, 0);
            var frequency = PitClockHz / Math.Max(2, pit.Channel2Divisor);
            return frequency is >= MinAudibleHz and <= MaxAudibleHz ? new SpeakerState(true, frequency) : new SpeakerState(false, 0);
        }
    }

    public void Reset() { }

    public void Advance(long cycles) { }
}
