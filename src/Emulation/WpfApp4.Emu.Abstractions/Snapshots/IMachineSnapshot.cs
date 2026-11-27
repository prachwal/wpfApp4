namespace WpfApp4.Emu.Abstractions.Snapshots;

/// <summary>Stan jednej maszyny podzielony na nazwane sekcje urządzeń.</summary>
public sealed record MachineSnapshot(string MachineKey, ushort FormatVersion, IReadOnlyDictionary<string, byte[]> Sections);

/// <summary>Maszyna potrafiąca zapisać i odtworzyć własne sekcje stanu.</summary>
public interface IMachineSnapshot
{
    string MachineKey { get; }

    IReadOnlyDictionary<string, byte[]> CaptureSections();

    void RestoreSections(IReadOnlyDictionary<string, byte[]> sections);
}
