using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Macintosh;

public sealed record MacMouseSnapshot(int PendingX, int PendingY, int PhaseCycles, bool XDirectionRightOrUp, bool YDirectionRightOrUp, bool DcdA, bool DcdB, bool LeftButton);

/// <summary>Classic Macintosh SCC/VIA quadrature mouse with bounded host-motion delivery.</summary>
public sealed class MacMouse(Via6522 via, Scc8530 scc, MacintoshBus bus)
{
    private const int CyclesPerEdge = 8_000; // HLE rate limit: at most one edge per axis per 1.02 ms.
    private int _pendingX;
    private int _pendingY;
    private int _phaseCycles;
    private bool _xDirectionRightOrUp;
    private bool _yDirectionRightOrUp;
    private bool _dcdA;
    private bool _dcdB;
    private bool _leftButton;

    public bool HasPendingMotion => _pendingX != 0 || _pendingY != 0;

    public void Move(int deltaX, int deltaY)
    {
        _pendingX = (int)Math.Clamp((long)_pendingX + deltaX, -32767, 32767);
        _pendingY = (int)Math.Clamp((long)_pendingY + deltaY, -32767, 32767);
    }

    public void SetButtons(bool leftButton)
    {
        _leftButton = leftButton;
        UpdatePortB();
    }

    public void Advance(long cycles)
    {
        if (_pendingX == 0 && _pendingY == 0) return;
        long elapsed = _phaseCycles + cycles;
        if (elapsed < CyclesPerEdge) { _phaseCycles = (int)elapsed; return; }
        _phaseCycles = (int)Math.Min(elapsed - CyclesPerEdge, CyclesPerEdge - 1); // At most one bounded phase per scheduler slice.
        PulseAxis(ref _pendingX, ref _dcdA, ref _xDirectionRightOrUp, 0x10, 0);
        PulseAxis(ref _pendingY, ref _dcdB, ref _yDirectionRightOrUp, 0x20, 1);
        if (_pendingX == 0 && _pendingY == 0) _phaseCycles = 0;
        bus.UpdateInterrupt();
    }

    public MacMouseSnapshot Capture() => new(_pendingX, _pendingY, _phaseCycles, _xDirectionRightOrUp, _yDirectionRightOrUp, _dcdA, _dcdB, _leftButton);

    public void Restore(MacMouseSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.PendingX is < -32767 or > 32767 || snapshot.PendingY is < -32767 or > 32767 || snapshot.PhaseCycles is < 0 or >= CyclesPerEdge)
            throw new ArgumentException("Invalid Macintosh mouse snapshot.", nameof(snapshot));
        _pendingX = snapshot.PendingX; _pendingY = snapshot.PendingY; _phaseCycles = snapshot.PhaseCycles;
        _xDirectionRightOrUp = snapshot.XDirectionRightOrUp; _yDirectionRightOrUp = snapshot.YDirectionRightOrUp;
        _dcdA = snapshot.DcdA; _dcdB = snapshot.DcdB; _leftButton = snapshot.LeftButton;
        UpdatePortB(); scc.SetDcd(0, _dcdA); scc.SetDcd(1, _dcdB); bus.UpdateInterrupt();
    }

    public void Reset()
    {
        _pendingX = _pendingY = _phaseCycles = 0;
        _xDirectionRightOrUp = _yDirectionRightOrUp = _dcdA = _dcdB = _leftButton = false;
        UpdatePortB(); scc.SetDcd(0, false); scc.SetDcd(1, false); bus.UpdateInterrupt();
    }

    /// <summary>
    /// One DCD edge moves the pointer one pixel (the ROM counts every edge of X1/Y1). At each edge the System reads X2/Y2 (VIA PB4/PB5):
    /// for motion to the right or up it must be the inverse of the new DCD level, for motion to the left or down equal to it (host Y grows downward).
    /// Measured with the Plus v3 ROM and System 4.1 (a count used to move two pixels, and the wrong way); MAME's mac128.cpp uses
    /// the same relation with the opposite DCD polarity (its comment: DCD is active low in hardware, active high to software).
    /// </summary>
    private void PulseAxis(ref int pending, ref bool dcd, ref bool directionRightOrUp, byte portBit, int channel)
    {
        if (pending == 0) return;
        bool positive = pending > 0;
        directionRightOrUp = channel == 0 ? positive : !positive; // right on X; up on Y, where host motion down is positive
        dcd = !dcd;
        bool quadratureHigh = directionRightOrUp ? !dcd : dcd;
        byte input = via.PortBInput;
        via.PortBInput = quadratureHigh ? (byte)(input | portBit) : (byte)(input & ~portBit);
        scc.SetDcd(channel, dcd);
        pending += positive ? -1 : 1;
    }

    private void UpdatePortB()
    {
        byte input = (byte)(via.PortBInput & ~0x08);
        via.PortBInput = _leftButton ? input : (byte)(input | 0x08);
    }
}
