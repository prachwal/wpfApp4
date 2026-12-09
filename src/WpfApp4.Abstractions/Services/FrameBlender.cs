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
    private uint[] _afterglow = [];
    private long _latestVersion;
    private bool _hasLatest;
    private bool _hasOlder;
    private bool _hasAfterglow;

    public int PixelCount => _hasLatest ? _latest.Length : 0;

    public bool HasFrame => _hasLatest;

    public void Push(ReadOnlySpan<uint> frame, long version)
    {
        if (!_hasLatest || frame.Length != _latest.Length)
        {
            _latest = new uint[frame.Length];
            _older = new uint[frame.Length];
            _afterglow = new uint[frame.Length];
            _hasOlder = false;
            _hasAfterglow = false;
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

    public void Compose(bool blend, Span<uint> destination) =>
        Compose(blend, 0, destination);

    public void Compose(bool blend, int phosphorDecayPercent, Span<uint> destination)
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

        if (phosphorDecayPercent > 0)
        {
            if (!_hasAfterglow)
            {
                destination[..Math.Min(destination.Length, _afterglow.Length)].CopyTo(_afterglow);
                _hasAfterglow = true;
            }
            else
            {
                PngFrameExporter.ApplyPhosphorDecay(destination, _afterglow, phosphorDecayPercent);
            }
        }
        else
        {
            _hasAfterglow = false;
        }
    }

    public void Reset()
    {
        _latest = [];
        _older = [];
        _afterglow = [];
        _latestVersion = 0;
        _hasLatest = false;
        _hasOlder = false;
        _hasAfterglow = false;
    }
}
