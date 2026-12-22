namespace WpfApp4.Emu.Machines.Pc;

/// <summary>Identity of one mounted raw disk image used to bind a controller snapshot to its media.</summary>
public sealed record Wd1003DiskIdentity(int Cylinders, int Heads, int SectorsPerTrack, long TotalSectors,
    bool IsWritable, string Path, long Length, long LastWriteTimeUtcTicks);

/// <summary>WD1003 task-file, transfer and timing state. Disk contents are not part of the snapshot.</summary>
public sealed record Wd1003ControllerState(ushort[] Buffer, byte Error, byte Features, byte SectorCount,
    byte SectorNumber, byte CylinderLow, byte CylinderHigh, byte DriveHead, byte Status, byte Control,
    int[] DriveHeads, int[] DriveSectorsPerTrack, int WordIndex, int SectorsRemaining, ushort ReadWord,
    byte? WriteLow, bool ByteReadPending, int Phase,
    long Clock, long[] LastActivityAt, bool[] LastWasWrite, long NextSectorReadyAt, bool SectorDelayArmPending,
    Wd1003DiskIdentity?[] Disks, int[]? HeadCylinders = null, bool TimedTransferPending = false, long PendingDelay = 0);
