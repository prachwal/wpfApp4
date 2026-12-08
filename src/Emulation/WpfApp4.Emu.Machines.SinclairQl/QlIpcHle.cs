namespace WpfApp4.Emu.Machines.SinclairQl;

/// <summary>Deterministic high-level IPC endpoint used in place of the 8049 instruction core.</summary>
public sealed class QlIpcHle
{
    private readonly Queue<byte> _keys = new();
    private byte _response;
    private byte _matrixRow = 0xFF;
    private int _responseBit;
    private bool _responseReady;

    public byte Response => _response;
    public bool BeepRequested { get; private set; }
    public int PendingKeys => _keys.Count;
    public bool ResponseReady => _responseReady;

    public void EnqueueKey(byte key) => _keys.Enqueue(key);
    public void SetMatrixRow(byte activeLowRow) => _matrixRow = activeLowRow;

    public void WriteNibble(byte nibble)
    {
        _responseReady = true;
        _responseBit = 0;
        switch (nibble & 0x0F)
        {
            case 0x01: _response = (byte)(_keys.Count > 0 ? 1 : 0); break;
            case 0x08: _response = _keys.Count > 0 ? _keys.Dequeue() : (byte)0; break;
            case 0x09: _response = _matrixRow; break;
            case 0x0A: BeepRequested = true; break;
            default: _response = 0xFF; break;
        }
    }

    /// <summary>Reads one serial response bit (MSB first), then releases IPC acknowledge after eight clocks.</summary>
    public bool ReadResponseBit()
    {
        if (!_responseReady) return false;
        bool value = ((_response >> (7 - _responseBit)) & 1) != 0;
        if (++_responseBit == 8) { _responseBit = 0; _responseReady = false; }
        return value;
    }

    public QlIpcSnapshot Capture() => new(_keys.ToArray(), _response, _matrixRow, BeepRequested, _responseBit, _responseReady);
    public void Restore(QlIpcSnapshot snapshot)
    {
        _keys.Clear();
        foreach (byte key in snapshot.Keys) _keys.Enqueue(key);
        _response = snapshot.Response; _matrixRow = snapshot.MatrixRow;
        BeepRequested = snapshot.BeepRequested; _responseBit = snapshot.ResponseBit; _responseReady = snapshot.ResponseReady;
    }
    public void Reset() { _keys.Clear(); _response = 0; BeepRequested = false; _matrixRow = 0xFF; _responseBit = 0; _responseReady = false; }
}

public sealed record QlIpcSnapshot(byte[] Keys, byte Response, byte MatrixRow, bool BeepRequested, int ResponseBit, bool ResponseReady);
