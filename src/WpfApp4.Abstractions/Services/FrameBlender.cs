namespace WpfApp4.Services;

/// <summary>
/// Keeps the last two distinct raw emulator frames and composes the presented frame
/// (50/50 temporal phosphor persistence, or the latest frame unblended).
/// Pushing the same version again overwrites the latest frame without shifting history.
/// </summary>
public sealed class FrameBlender
{
    private uint[] _latest = [];
    private uint[] _older = [];
    private long _latestVersion;
    private bool _hasLatest;
    private bool _hasOlder;

    public int PixelCount => _hasLatest ? _latest.Length : 0;

    public bool HasFrame => _hasLatest;

    public void Push(ReadOnlySpan<uint> frame, long version)
    {
        if (!_hasLatest || frame.Length != _latest.Length)
        {
            _latest = new uint[frame.Length];
            _older = new uint[frame.Length];
            _hasOlder = false;
        }
        else if (version != _latestVersion)
        {
            (_latest, _older) = (_older, _latest);
            _hasOlder = true;
        }

        frame.CopyTo(_latest);
        _latestVersion = version;
        _hasLatest = true;
    }

    public void Compose(bool blend, Span<uint> destination)
    {
        if (!_hasLatest)
        {
            return;
        }

        if (blend && _hasOlder)
        {
            PngFrameExporter.BlendFrames50(_older, _latest, destination);
        }
        else
        {
            _latest.AsSpan().CopyTo(destination);
        }
    }

    public void Reset()
    {
        _latest = [];
        _older = [];
        _latestVersion = 0;
        _hasLatest = false;
        _hasOlder = false;
    }
}
