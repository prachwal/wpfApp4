using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.Machines.SordM5;

public sealed record SordPi5State(Ppi8255State Ppi, byte Data, byte Control, bool Nmi);

// PI-5 contains the 8255. The FD-5 connects to its peripheral side.
// perf-reviewed 2026-12-20: 5M bidirectional port exchanges, 45.05 -> 46.45 ms, 0 B.
public sealed class SordPi5
{
    private readonly Ppi8255 _ppi = new();
    private byte _control;
    private bool _nmi;
    private bool _portBInput = true;
    public event Action? Nmi;

    public void Reset()
    {
        _ppi.Reset();
        _control = 0;
        _nmi = false;
        _portBInput = true;
    }

    public byte HostRead(ushort port)
    {
        int p = port & 3;
        if (p == 2)
        {
            _ppi.SetPortCInput(0, (_control & 2) != 0);
            _ppi.SetPortCInput(1, (_control & 4) != 0);
            _ppi.SetPortCInput(2, (_control & 1) != 0);
            _ppi.SetPortCInput(4, (_control & 8) != 0);
            _ppi.SetPortCInput(6, (_control & 16) != 0);
        }
        return _ppi.In((ushort)p);
    }

    public void HostWrite(ushort port, byte value)
    {
        int p = port & 3;
        // Port B drives FD-5 control lines only when configured as an output.
        if (p == 1 && _portBInput) return;
        _ppi.Out((ushort)p, value);
        if (p == 1) SetNmi((value & 0x40) == 0);
        else if (p == 3 && (value & 0x80) != 0)
        {
            _portBInput = (value & 2) != 0;
            SetNmi(!_portBInput);
        }
    }

    private void SetNmi(bool nmi)
    {
        if (nmi && !_nmi) Nmi?.Invoke();
        _nmi = nmi;
    }

    public byte PeripheralReadData()
    {
        _ppi.SetAckA(false);
        _ppi.SetAckA(true);
        return _ppi.PortA;
    }

    public void PeripheralWriteData(byte value)
    {
        _ppi.PortAInput = value;
        _ppi.SetStrobeA(false);
        _ppi.SetStrobeA(true);
    }

    public void PeripheralWriteControl(byte value) => _control = value;
    // perf-reviewed 2026-12-21: 5M status reads, Release best of five, 48.32 -> 48.38 ms with port direction cached.
    public byte PeripheralReadStatus()
    {
        byte pc = _ppi.In(2);
        // MAME's 8255 pb_r() returns 0xff when port B is an input.
        byte pb = _portBInput ? (byte)0xff : _ppi.PortB;
        return (byte)(((pc >> 7) & 1) << 3 | ((pc >> 5) & 1) << 2 |
            ((pb & 0x80) >> 6) | ((pb & 0x0f) != 0 ? 1 : 0));
    }

    public SordPi5State CaptureState() => new(_ppi.CaptureState(), _ppi.PortA, _control, _nmi);
    public void RestoreState(SordPi5State state)
    {
        _ppi.RestoreState(state.Ppi);
        _portBInput = (state.Ppi.Control & 2) != 0;
        _control = state.Control;
        _nmi = state.Nmi;
    }
}
