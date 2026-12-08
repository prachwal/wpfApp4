using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.AtariSt;

public sealed record AtariStMidiAciaSnapshot(byte Control, byte LastTransmitted, byte ReceiveData);

/// <summary>Separate MC6850 MIDI ACIA; no host MIDI backend is connected by this MVP.</summary>
public sealed class AtariStMidiAcia : IDevice
{
    private byte _control;
    private byte _lastTransmitted;
    private byte _receiveData = 0xFF;
    public string Name => "Atari ST MIDI ACIA";
    public byte Read(int register) => (register & 1) == 0 ? (byte)(_control == 0 ? 0x02 : 0x02) : _receiveData;
    public void Write(int register, byte value)
    {
        if ((register & 1) == 0) _control = value;
        else _lastTransmitted = value;
    }
    public byte LastTransmitted => _lastTransmitted;
    public AtariStMidiAciaSnapshot CaptureState() => new(_control, _lastTransmitted, _receiveData);
    public void RestoreState(AtariStMidiAciaSnapshot snapshot)
    { ArgumentNullException.ThrowIfNull(snapshot); _control = snapshot.Control; _lastTransmitted = snapshot.LastTransmitted; _receiveData = snapshot.ReceiveData; }
    public void Reset() { _control = 0; _lastTransmitted = 0; _receiveData = 0xFF; }
    public void Advance(long cycles) { }
}
