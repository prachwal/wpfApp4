namespace WpfApp4.Emu.Abstractions.Debugging;

public interface IMachineObserver
{
    bool ShouldBreak(uint pc) => false;

    void OnStep(in StepTrace trace)
    {
    }

    void OnBusAccess(uint address, byte value, bool isWrite)
    {
    }
}
