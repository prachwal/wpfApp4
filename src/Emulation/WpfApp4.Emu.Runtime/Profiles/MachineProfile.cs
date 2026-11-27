using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Runtime.Profiles;

public sealed record MachineProfile(string Name, string Cpu, long CpuClockHz,
    IReadOnlyList<RegionSpec> Memory, IReadOnlyList<DeviceSpec> Devices, IReadOnlyList<PortSpec> Ports,
    IReadOnlyDictionary<string, string>? Options = null,
    long? DeviceClockHz = null,
    string? DisplayName = null,
    MediaSpec? Media = null,
    BoardSection? Board = null);

/// <summary>Stała część płyty (sekcja <c>board</c>): gniazda ISA, dostępny RAM i zegary; wybór użytkownika musi mieścić się w tych listach.</summary>
public sealed record BoardSection(IReadOnlyList<BoardSlot>? Slots, IReadOnlyList<int>? RamKb, int DefaultRamKb,
    IReadOnlyList<long>? ClocksHz, long DefaultClockHz, IReadOnlyList<string>? Onboard = null,
    IReadOnlyList<ParameterSpec>? Parameters = null,
    IReadOnlyList<string>? Planar = null,
    BoardTiming? Timing = null);

/// <summary>Gniazdo płyty; <see cref="Bus"/> to "isa8", "isa16" albo "mca".</summary>
public sealed record BoardSlot(string Id, string Bus, string? Label = null);

/// <summary>Domyślne nośniki maszyny (nazwy plików względem images/&lt;maszyna&gt;/); brakujący plik jest pomijany, a opcja Emulation:* ma pierwszeństwo.</summary>
public sealed record MediaSpec(string? HardDisk = null, string? FloppyA = null);

public sealed record RegionSpec(string Kind, uint Start, uint Length, string? Rom = null);
public sealed record DeviceSpec(string Type, string Name, uint? Start = null, uint? Length = null,
    IReadOnlyDictionary<string, string>? Args = null);
/// <param name="DecodeLowByte">Płyta dekoduje tylko A0-A7 (np. TRS-80): zakres jest powielony dla każdego starszego bajtu adresu,
/// bo Z80 przy <c>OUT (n),A</c> wystawia A na A8-A15.</param>
public sealed record PortSpec(string Device, ushort Start, ushort Count, bool DecodeLowByte = false);
public sealed record BuiltMachine(Machine Machine, IReadOnlyDictionary<string, WpfApp4.Emu.Abstractions.IDevice> Devices);
