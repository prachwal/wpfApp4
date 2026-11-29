using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Vic20;

/// <summary>VIC-20 datasette wiring: VIA1 CA2 controls the motor, VIA2 CA1 reads and PB3 writes tape data.</summary>
public sealed class Vic20TapeDeck : TapDeckBase
{
    private readonly Via6522 _via1;
    private readonly Via6522 _via2;

    public Vic20TapeDeck(Via6522 via1, Via6522 via2, long clockHz) : base(clockHz)
    {
        _via1 = via1;
        _via2 = via2;
    }

    public override string Name => "VIC-20 datasette";
    internal void ReplaceSavedPulses(IReadOnlyList<int> pulses) => base.ReplaceRecordedPulses(pulses);
    protected override bool WriteLevel => (_via2.PortBOutput & 0x08) != 0;
    protected override bool IsC16Tap => false;
    protected override byte PlatformId => 1;
    /// <summary>VIA1 CA2 low in manual output mode means motor on.</summary>
    public override bool MotorOn => (_via1.Peek(12) & 0x0E) >= 0x08 && !_via1.Ca2;
    protected override int[] ParseImage(ReadOnlySpan<byte> data) => TapDeckBase.ParseTap(data, allowC16: false);

    protected override void OnPulse()
    {
        _via2.SetCa1(true);
        _via2.SetCa1(false);
        _via2.SetCa1(true);
    }

    public static int[] ParseTap(byte[] data) => TapDeckBase.ParseTap(data, allowC16: false);
}
