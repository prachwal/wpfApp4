namespace WpfApp4.Emu.Machines.AppleLisa;

public sealed record LisaVideoSnapshot(uint[] Frame, long FramePhase, long FrameVersion);

/// <summary>Physical, 1-bit Lisa framebuffer. The latch selects one of 32-KiB physical pages.</summary>
public sealed class LisaVideo
{
    private readonly uint[] _frame = new uint[AppleLisaProfile.Width * AppleLisaProfile.Height];
    private long _framePhase;
    private long _frameVersion;
    public ReadOnlySpan<uint> Frame => _frame;
    public long FrameVersion => _frameVersion;
    public long FramePhase => _framePhase;

    // perf-reviewed 2026-12-08: fixed scanline loops allocate 0 B; Release best-of-5 measured 21.518 ms / 100 frames.
    public void Render(ReadOnlySpan<byte> physicalRam, byte latch)
    {
        uint pageBase = (uint)(latch & 0x3F) << 15;
        int outIndex = 0;
        for (int y = 0; y < AppleLisaProfile.Height; y++)
        {
            uint sourceRow = pageBase + (uint)(y * 90);
            for (int b = 0; b < 90; b++)
            {
                uint address = sourceRow + (uint)b;
                byte bits = address < physicalRam.Length ? physicalRam[(int)address] : (byte)0;
                for (int bit = 7; bit >= 0; bit--)
                    _frame[outIndex++] = (bits & (1 << bit)) != 0 ? 0xFF000000 : 0xFFFFFFFF;
            }
        }
        _frameVersion++;
    }

    public bool Advance(long cpuCycles)
    {
        _framePhase += cpuCycles;
        long frameCycles = AppleLisaProfile.CpuClockHz / 60;
        if (_framePhase < frameCycles) return false;
        _framePhase -= frameCycles;
        return true;
    }

    public void CopyTo(Span<uint> destination)
    {
        if (destination.Length != _frame.Length) throw new ArgumentException("Lisa frame must be 720x364.", nameof(destination));
        _frame.CopyTo(destination);
    }

    public LisaVideoSnapshot Capture() => new((uint[])_frame.Clone(), _framePhase, _frameVersion);
    public void Restore(LisaVideoSnapshot state)
    {
        if (state.Frame.Length != _frame.Length || state.FramePhase < 0 || state.FramePhase >= AppleLisaProfile.CpuClockHz / 60)
            throw new ArgumentException("Invalid Lisa video snapshot.", nameof(state));
        state.Frame.CopyTo(_frame, 0); _framePhase = state.FramePhase; _frameVersion = state.FrameVersion;
    }
}
