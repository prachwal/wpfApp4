namespace WpfApp4.Terminal.Parsing;

internal interface IEmulatorEvents
{
    void Bell();

    void HostOutput(ReadOnlySpan<byte> data);

    void ModeChanged();

    void Scrolled(int lines);

    void PowerCycleRequested() { }
}
