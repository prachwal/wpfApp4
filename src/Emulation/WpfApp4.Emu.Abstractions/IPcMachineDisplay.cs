namespace WpfApp4.Emu.Abstractions;

public interface IPcMachineDisplay : IMachineDisplay
{
    ReadOnlySpan<ushort> Attributes { get; }
    long CopyAttributesTo(Span<ushort> destination);
    long CopyFrameTo(Span<byte> cells, Span<ushort> attributes);
}
