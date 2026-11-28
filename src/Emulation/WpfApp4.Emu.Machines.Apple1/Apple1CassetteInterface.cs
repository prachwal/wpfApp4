using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cassette;

namespace WpfApp4.Emu.Machines.Apple1;

/// <summary>
/// Apple Cassette Interface at $C000-$C0FF: every access toggles the tape output flip-flop, and a read returns the
/// tape input comparator in bit 7. The real card gates that signal into address bit 0 of its PROM; returning
/// $FF/$00 is a simplification inherited from the imported code. The PROM itself ($C100) is a separate,
/// optional ROM. The recorder is not touched by the RESET key.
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

    public byte Read(uint offset)
    {
        _outputLevel = !_outputLevel;
        return _inputLevel ? (byte)0xFF : (byte)0x00;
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
