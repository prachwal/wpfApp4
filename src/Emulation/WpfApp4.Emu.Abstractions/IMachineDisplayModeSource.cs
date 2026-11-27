namespace WpfApp4.Emu.Abstractions;

/// <summary>A display whose text grid changes dimensions while the machine is running.</summary>
public interface IMachineDisplayModeSource
{
    event Action<int, int>? DisplayModeChanged;
}
