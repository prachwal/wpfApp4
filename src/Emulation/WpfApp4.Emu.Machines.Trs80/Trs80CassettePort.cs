using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cassette;

namespace WpfApp4.Emu.Machines.Trs80;

/// <summary>
/// Cassette and video mode latch at I/O port $FF. Bits 0-1 drive the tape output (three levels), bit 2 the motor
/// relay, bit 3 selects 32 columns. Bit 7 of a read is a flip-flop: a rising edge from the tape sets it and any
/// write to the port clears it, so that CLOAD cannot miss a short pulse.
/// </summary>
public sealed class Trs80CassettePort : IDevice
{
    private byte _latch;
    private bool _inputLevel;
    private bool _inputPulse;

    public Trs80CassettePort(long clockHz = Trs80Machine.ClockHz)
    {
        Deck = new CassetteDeck(
            () => (_latch & 0x04) != 0, SetTapeInput, () => (_latch & 0x03) == 0x01, clockHz, "TRS-80",
            sampleOut: () => (_latch & 0x03) switch
            {
                0x01 => 0xC0,
                0x02 => 0x40,
                _ => 0x80,
            });
    }

    public string Name => "TRS-80 cassette port";

    /// <summary>The recorder. The computer only switches its motor; the buttons are pressed by the user.</summary>
    public CassetteDeck Deck { get; }

    /// <summary>Last byte written to the port; used by save states.</summary>
    public byte Latch => _latch;

    /// <summary>Told about the column mode whenever the latch changes.</summary>
    public Action<bool>? WideCharactersChanged { get; set; }

    public byte Read() => _inputPulse ? (byte)0x80 : (byte)0x00;

    public void Write(byte value)
    {
        _latch = value;
        _inputPulse = false;
        WideCharactersChanged?.Invoke((value & 0x08) != 0);
    }

    public void SetTapeInput(bool level)
    {
        if (level && !_inputLevel)
        {
            _inputPulse = true;
        }

        _inputLevel = level;
    }

    // RESET clears the latch (motor off). The recorder keys stay as the user left them.
    public void Reset()
    {
        _inputPulse = false;
        Write(0);
    }

    public void Advance(long cycles) => Deck.Advance(cycles);
}
