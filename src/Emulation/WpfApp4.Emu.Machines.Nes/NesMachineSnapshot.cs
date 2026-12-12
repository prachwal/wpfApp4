using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Nes;

/// <summary>
/// The saved state of a <see cref="NesMachine"/>, taken between two CPU instructions: the CPU core, the bus side (master clock, open bus,
/// RAM, PPU, APU, DMA, both pads and the audio resampler, in one section written by <c>NesStateIo</c>) and the mapper (PRG-RAM, CHR-RAM,
/// nametable RAM and bank registers). It does not hold the ROM: a snapshot belongs to the cartridge it was taken with, which the machine
/// checks by profile and mapper type, not by content.
/// </summary>
public sealed record NesMachineSnapshot(ushort FormatVersion, string ProfileId, string MapperType, CpuSnapshot Cpu, byte[] Devices, byte[] Mapper);
