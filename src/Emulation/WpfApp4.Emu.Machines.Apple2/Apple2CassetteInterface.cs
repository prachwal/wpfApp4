using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cassette;

namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Apple II cassette comparator and output toggle at $C020/$C060.</summary>
public sealed class Apple2CassetteInterface : IDevice
{
    private readonly long _clockHz;
    private CassetteDeck _deck;
    private bool _inputLevel;
    private bool _outputLevel;

    public Apple2CassetteInterface(long clockHz = Apple2Machine.ClockHz)
    {
        _clockHz = clockHz;
        _deck = CreateDeck();
    }

    public string Name => "Apple II cassette interface";
    public CassetteDeck Deck => _deck;
    public bool OutputLevel => _outputLevel;
    public byte ReadInput() => _inputLevel ? (byte)0x00 : (byte)0x80;
    public void ToggleOutput() => _outputLevel = !_outputLevel;

    public void Insert(string path, bool writable = false)
    {
        CassetteDeck deck = CreateDeck();
        deck.Insert(path, writable);
        _deck = deck;
        _inputLevel = false;
    }

    public void Play() => _deck.Play();
    public void Record() => _deck.Record();
    public void Stop() => _deck.Stop();
    public void Rewind() => _deck.Rewind();
    public void Eject() { _deck.Eject(); _inputLevel = false; }
    public void Reset() => _outputLevel = false;
    public void Advance(long cycles) => _deck.Advance(cycles);

    private CassetteDeck CreateDeck() => new(static () => true, level => _inputLevel = level,
        () => _outputLevel, _clockHz, "Apple II cassette");
}
