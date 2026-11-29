using WpfApp4.Emu.Devices.Cassette;

namespace WpfApp4.Emu.Machines.Plus4;

/// <summary>Plus/4 datasette wiring: port $01 controls motor and tape edges toggle the read line.</summary>
public sealed class Plus4TapeDeck : TapDeckBase
{
    private readonly Func<bool> _motor;
    private readonly Func<bool> _writeLevel;

    public Plus4TapeDeck(Func<bool> motorOn, long clockHz, Func<bool>? writeLevel = null) : base(clockHz, startLevel: false)
    {
        _motor = motorOn;
        _writeLevel = writeLevel ?? (() => false);
    }
    public override string Name => "Plus/4 datasette";
    public override bool MotorOn => _motor();
    protected override bool WriteLevel => _writeLevel();
    protected override bool IsC16Tap => true;
    protected override byte PlatformId => 2;
    public bool StartLevel { get => InitialReadLevel; set => InitialReadLevel = value; }
    public bool ReadLevel => CurrentReadLevel;

    /// <summary>Loads pulse timings directly for machine tests.</summary>
    public void Load(IReadOnlyList<int> pulses, string name) => base.LoadPulses(pulses, name);
    protected override int[] ParseImage(ReadOnlySpan<byte> data) => TapDeckBase.ParseTap(data, allowC16: true);
    protected override void OnPulse() => CurrentReadLevel = !CurrentReadLevel;

    public static int[] ParseTap(byte[] data) => TapDeckBase.ParseTap(data, allowC16: true);
}
