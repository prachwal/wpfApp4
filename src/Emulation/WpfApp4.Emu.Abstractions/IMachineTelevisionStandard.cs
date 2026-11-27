namespace WpfApp4.Emu.Abstractions;

/// <summary>Region systemu telewizyjnego używana przez obraz maszyny.</summary>
public interface IMachineTelevisionStandard
{
    bool IsPal { get; }
}
