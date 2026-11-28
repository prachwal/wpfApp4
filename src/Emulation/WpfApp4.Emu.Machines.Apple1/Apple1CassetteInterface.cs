using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cassette;

namespace WpfApp4.Emu.Machines.Apple1;

/// <summary>
/// Apple Cassette Interface at $C000-$C0FF. Every access toggles the tape output flip-flop. The 256-byte PROM is
/// mirrored here, and for reads of odd addresses from $C081 up the tape input amplifier gates PROM address bit 0:
/// the software sees two different bytes depending on the signal. Source: the circuit description at
/// https://www.sbprojects.net/projects/apple1/aci.php. Without a PROM image there are no bytes to gate, so a read
/// returns $FF or $00 to still expose the input. The recorder is not touched by the RESET key.
/// </summary>
public sealed class Apple1CassetteInterface : IMemoryMapped
{
    private bool _motorOn;
    private bool _outputLevel;
    private bool _inputLevel;

    public Apple1CassetteInterface(long clockHz = Apple1Machine.ClockHz)
    {
        // The card has no motor control, so the "motor" follows the transport buttons of the recorder.
        Deck = new CassetteDeck(
            () => _motorOn, level => _inputLevel = level, () => _outputLevel,
            clockHz, "Apple I ACI", sampleOut: () => _outputLevel ? (byte)0xC0 : (byte)0x40);
    }

    public string Name => "Apple I cassette interface";

    /// <summary>The recorder, for reading its state. Use the transport methods here, which also run the motor.</summary>
    public CassetteDeck Deck { get; }

    /// <summary>The PROM image also visible at $C100, or null when the user has none.</summary>
    public ReadOnlyMemory<byte>? Prom { get; set; }

    public byte Read(uint offset)
    {
        _outputLevel = !_outputLevel;
        if (Prom is not { } prom)
        {
            return _inputLevel ? (byte)0xFF : (byte)0x00;
        }

        // A signal above the comparator reference leaves A0 alone; otherwise A0 is forced low.
        bool gated = (offset & 0x81) == 0x81 && !_inputLevel;
        return prom.Span[(int)(gated ? offset & 0xFE : offset)];
    }

    public void Write(uint offset, byte value) => _outputLevel = !_outputLevel;

    public void Reset() => _outputLevel = false;

    public void Advance(long cycles)
    {
        Deck.Advance(cycles);
        if (Deck.Mode == CassetteMode.Stopped)
        {
            _motorOn = false;
        }
    }

    public void Insert(string path, bool writable)
    {
        Stop();
        Deck.Insert(path, writable);
        _inputLevel = false;
    }

    public void Eject()
    {
        _motorOn = false;
        Deck.Eject();
    }

    public void Play()
    {
        Deck.Play();
        _motorOn = Deck.Mode == CassetteMode.Playing;
    }

    public void Record()
    {
        Deck.Record();
        _motorOn = Deck.Mode == CassetteMode.Recording;
    }

    public void Stop()
    {
        Deck.Stop();
        _motorOn = false;
    }

    public void Rewind()
    {
        Deck.Rewind();
        _motorOn = Deck.Mode == CassetteMode.Rewinding;
    }
}
