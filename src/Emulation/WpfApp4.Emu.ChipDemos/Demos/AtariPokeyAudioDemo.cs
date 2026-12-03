using System.Globalization;
using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Krótka sekwencja prezentująca kolejno kanały audio POKEY i ich miks.</summary>
public sealed class AtariPokeyAudioDemo : ChipDemo
{
    private readonly AtariPokey _pokey = new();
    private readonly short[] _buffer = new short[1024];
    private long _elapsed;
    private int _part = -1;
    public override string Id => "atari.pokey.audio";
    public override string Chip => "POKEY";
    public override string Group => "Atari 800";
    public override string Title => "Atari POKEY — cztery kanały";
    public override string Description => "Autorska pętla przechodzi przez cztery kanały, a następnie gra ich miks. Podgląd pokazuje wspólny przebieg wyjściowy.";
    public override long ClockHz => AtariPokey.ClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events;
    protected override void OnReset()
    {
        _pokey.Reset();
        _elapsed = 0;
        _part = -1;
        Audio = new();
        SetPart(0);
    }
    protected override void OnStep(long cycles)
    {
        var remaining = cycles;
        while (remaining > 0)
        {
            var boundary = ClockHz / 2 - _elapsed % (ClockHz / 2);
            var chunk = Math.Min(remaining, Math.Min(boundary, ClockHz / 50));
            var next = (int)(_elapsed / (ClockHz / 2)) % 5;
            if (next != _part) SetPart(next);
            _pokey.Advance(chunk);
            _elapsed += chunk;
            remaining -= chunk;
            int count;
            do
            {
                count = _pokey.ReadSamples(_buffer);
                for (var i = 0; i < count; i++)
                {
                    EmitSample(_buffer[i]);
                }
            }
            while (count == _buffer.Length);
        }
    }
    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        var chip = new AtariPokey();
        var pcm = new short[4410];
        for (var part = 0; part < 5; part++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Configure(chip, part);
            chip.Advance(AtariPokey.ClockHz / 10);
            chip.ReadSamples(pcm);
            var hasAudio = pcm.Any(static sample => sample != 0);
            var label = part == 4 ? "Miks" : $"Kanał {(part + 1).ToString(CultureInfo.InvariantCulture)}";
            var actual = hasAudio ? $"{label} generuje audio" : "cisza";
            yield return DemoCheck.True($"{label} generuje audio", hasAudio, "próbki niezerowe", actual);
        }
    }
    protected override IReadOnlyList<RegisterView> ReadRegisters() => Enumerable.Range(0, 9).Select(i => new RegisterView(i < 8 ? $"AU{(i % 2 == 0 ? "DF" : "DC")}{i / 2 + 1}" : "AUDCTL", i, _pokey.ReadAudioRegister(i))).ToArray();
    private void SetPart(int part)
    {
        if (part == _part)
        {
            return;
        }

        _part = part;
        _pokey.Reset();
        Configure(_pokey, part);
        Record("audio", part == 4 ? "Miks czterech kanałów" : $"Kanał {part + 1}");
    }
    private static void Configure(AtariPokey pokey, int part)
    {
        for (var channel = 0; channel < 4; channel++)
        {
            var enabled = part == 4 || part == channel;
            pokey.Write((uint)(channel * 2), (byte)(36 + channel * 13));
            pokey.Write((uint)(channel * 2 + 1), enabled ? (byte)(0xA8 | (channel + 1)) : (byte)0);
        }
    }
}
