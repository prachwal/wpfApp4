using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Msx;

/// <summary>
/// MSX1 <c>.cas</c> cassette deck parser and transport controller.
/// Locates standard 8-byte MSX tape sync headers (<c>1F A6 DE BA CC 13 7D 74</c>),
/// tracks parsed block count, tape name, and transport state (play/stop/rewind/eject).
/// </summary>
public sealed class MsxCassetteDeck : IDevice
{
    /// <summary>Standard 8-byte MSX .cas block sync header.</summary>
    public static ReadOnlySpan<byte> SyncHeader => [0x1F, 0xA6, 0xDE, 0xBA, 0xCC, 0x13, 0x7D, 0x74];

    private readonly Lock _gate = new();
    private List<byte[]> _blocks = [];
    private int _currentBlockIndex;
    private volatile bool _isPlaying;
    private string? _tapeName;

    public string Name => "MSX Cassette Deck";

    public void Advance(long cycles) => ArgumentOutOfRangeException.ThrowIfNegative(cycles);

    public bool HasTape
    {
        get
        {
            lock (_gate)
            {
                return _blocks.Count > 0;
            }
        }
    }

    public bool IsPlaying => _isPlaying;

    public string? TapeName
    {
        get
        {
            lock (_gate)
            {
                return _tapeName;
            }
        }
    }

    public int BlockCount
    {
        get
        {
            lock (_gate)
            {
                return _blocks.Count;
            }
        }
    }

    public int CurrentBlockIndex
    {
        get
        {
            lock (_gate)
            {
                return _currentBlockIndex;
            }
        }
    }

    public void Load(string name, ReadOnlySpan<byte> data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (data.IsEmpty)
        {
            throw new InvalidDataException("CAS image cannot be empty.");
        }

        int firstHeader = data.IndexOf(SyncHeader);
        if (firstHeader < 0)
        {
            throw new InvalidDataException("CAS image does not contain a valid MSX cassette sync header (1F A6 DE BA CC 13 7D 74).");
        }

        List<byte[]> parsedBlocks = [];
        int offset = firstHeader;
        while (offset >= 0 && offset < data.Length)
        {
            int payloadStart = offset + SyncHeader.Length;
            if (payloadStart > data.Length)
            {
                break;
            }

            int nextRelative = data[payloadStart..].IndexOf(SyncHeader);
            int payloadEnd = nextRelative >= 0 ? payloadStart + nextRelative : data.Length;
            parsedBlocks.Add(data[payloadStart..payloadEnd].ToArray());
            offset = nextRelative >= 0 ? payloadEnd : -1;
        }

        if (parsedBlocks.Count == 0)
        {
            throw new InvalidDataException("CAS image contains no data blocks.");
        }

        lock (_gate)
        {
            _blocks = parsedBlocks;
            _tapeName = name;
            _currentBlockIndex = 0;
            _isPlaying = false;
        }
    }

    public bool Play()
    {
        lock (_gate)
        {
            if (_blocks.Count == 0)
            {
                return false;
            }

            if (_currentBlockIndex >= _blocks.Count)
            {
                _currentBlockIndex = 0;
            }

            _isPlaying = true;
            return true;
        }
    }

    public bool Stop()
    {
        lock (_gate)
        {
            if (_blocks.Count == 0)
            {
                return false;
            }

            _isPlaying = false;
            return true;
        }
    }

    public bool Rewind()
    {
        lock (_gate)
        {
            if (_blocks.Count == 0)
            {
                return false;
            }

            _isPlaying = false;
            _currentBlockIndex = 0;
            return true;
        }
    }

    public bool Eject()
    {
        lock (_gate)
        {
            bool hadTape = _blocks.Count > 0;
            _blocks = [];
            _tapeName = null;
            _currentBlockIndex = 0;
            _isPlaying = false;
            return hadTape;
        }
    }

    public void Reset() => _ = Rewind();

    public ReadOnlyMemory<byte> GetBlock(int index)
    {
        lock (_gate)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _blocks.Count);
            return _blocks[index];
        }
    }

    public bool TryReadNextBlock(out ReadOnlyMemory<byte> block)
    {
        lock (_gate)
        {
            if (!_isPlaying || _currentBlockIndex >= _blocks.Count)
            {
                block = ReadOnlyMemory<byte>.Empty;
                return false;
            }

            block = _blocks[_currentBlockIndex++];
            if (_currentBlockIndex >= _blocks.Count)
            {
                _isPlaying = false;
            }

            return true;
        }
    }
}
