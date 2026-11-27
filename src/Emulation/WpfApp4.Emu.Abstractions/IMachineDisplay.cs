namespace WpfApp4.Emu.Abstractions;

/// <summary>A machine-owned text display that can be copied to a host monitor.</summary>
public interface IMachineDisplay
{
    long FrameVersion { get; }
    ReadOnlySpan<byte> TextCells { get; }
    int Columns { get; }
    int Rows { get; }

    long CopyTextCellsTo(Span<byte> destination)
    {
        if (destination.Length != Columns * Rows) throw new ArgumentException("Bufor docelowy musi odpowiadać wymiarom obrazu.", nameof(destination));
        TextCells.CopyTo(destination);
        return FrameVersion;
    }
}
