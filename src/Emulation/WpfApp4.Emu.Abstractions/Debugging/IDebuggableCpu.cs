namespace WpfApp4.Emu.Abstractions.Debugging;

public interface IDebuggableCpu : ICpuCore
{
    IReadOnlyList<RegisterValue> Registers { get; }

    long GetRegister(string name);

    void SetRegister(string name, long value);
}
