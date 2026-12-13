namespace WpfApp4.Emu.Machines.AppleLisa;

/// <summary>
/// The floppy-disk controller of the I/O board: the 68000 leaves a command block in the shared RAM
/// (<see cref="AppleLisaBus.FloppyRam"/>, physical $00C000-$00C7FF on the odd byte lane) and this class answers it as the
/// 6504 firmware would, because the controller's own 4 KiB ROM is not available. The drive holds one 400K medium.
/// </summary>
public sealed class LisaFloppyController
{
    private LisaDiskImage? _disk;

    /// <summary>The medium in the drive, or null when it is empty.</summary>
    public LisaDiskImage? Disk => _disk;

    public bool DiskInserted => _disk is not null;

    /// <summary>Puts a medium in the drive; false while another one is already there.</summary>
    public bool Insert(LisaDiskImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (_disk is not null) return false;
        _disk = image;
        return true;
    }

    /// <summary>Takes the medium out and returns it, or null when the drive was empty. The caller writes it back.</summary>
    public LisaDiskImage? Eject()
    {
        LisaDiskImage? disk = _disk;
        _disk = null;
        return disk;
    }
}
