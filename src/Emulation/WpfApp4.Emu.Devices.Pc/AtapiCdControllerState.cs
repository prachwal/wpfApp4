namespace WpfApp4.Emu.Devices.Pc;

/// <summary>Stan rejestrów i transferu PIO kontrolera ATAPI. Obraz pozostaje zamontowany poza migawką.</summary>
public sealed record AtapiCdControllerState(string? MediaIdentity, byte[] Packet, int PacketLength,
    byte[] Small, int SmallPos, long ReadLba, int ReadLeft, byte[] Sector, int SectorPos,
    byte[] Chunk, int ChunkPos, int OutLeft, int ByteLimit, byte Error, byte Features,
    byte SectorCount, byte SectorNumber, byte CylinderLow, byte CylinderHigh, byte DriveHead,
    byte Status, byte Control, byte SenseKey, byte Asc, byte Ascq, bool HighPending,
    bool Locked, ushort LastWord, int Phase, long Clock, long ActivityAt, bool Attention);
