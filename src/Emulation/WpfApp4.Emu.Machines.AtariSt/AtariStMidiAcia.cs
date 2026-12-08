using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.AtariSt;

public sealed record AtariStMidiAciaSnapshot(byte Control, byte LastTransmitted, byte ReceiveData);

/// <summary>Separate MC6850 MIDI ACIA; no host MIDI backend is connected by this MVP.</summary>
public sealed class AtariStMidiAcia : IDevice
{
    private readonly Mc6850Acia _acia = new(receiveCapacity: 16, defaultReceiveData: 0xFF);
    public string Name => "Atari ST MIDI ACIA";
    public byte Status => _acia.Status;
    public byte LastTransmitted => _acia.LastTransmitted;
    public byte Read(int register) => _acia.Read(register);
    public void Write(int register, byte value) => _acia.Write(register, value);
    public AtariStMidiAciaSnapshot CaptureState() => new(_acia.Control, _acia.LastTransmitted, _acia.ReceiveData);
    public void RestoreState(AtariStMidiAciaSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _acia.RestoreState(snapshot.Control, snapshot.LastTransmitted, snapshot.ReceiveData, []);
    }
    public void Reset() => _acia.Reset();
    public void Advance(long cycles) { }
}
