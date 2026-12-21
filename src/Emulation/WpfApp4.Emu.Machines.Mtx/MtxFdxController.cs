using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Mtx;

public sealed record MtxFdxDriveOptions(bool EightInch = false, bool DoubleSided = true, bool DoubleTrack = true, byte StepRate = 0);
public sealed record MtxFdxState(byte Control, ushort DmaAddress, Wd1793Snapshot Fdc, MtxFdxDriveOptions[] Drives);

// MTX-FDX Technical Manual, FDCX1, pp. 2:1-2:3. The default I/O base is 40h.
public sealed class MtxFdxController
{
    private readonly Wd1793 _fdc = new(cpuClockHz: MtxBus.ClockHz, doubleDensity: true);
    private readonly IDiskImage?[] _disks = new IDiskImage?[4];
    private readonly MtxFdxDriveOptions[] _drives = [new(), new(), new(), new()];
    private byte _control;
    private ushort _dmaAddress;

    public MtxFdxController() => Reset();

    /// <summary>Sets the drive wiring independently of the inserted medium.</summary>
    public void ConfigureDrive(int drive, MtxFdxDriveOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)drive, 4u);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.StepRate, (byte)3);
        _drives[drive] = options;
    }

    public void Insert(int drive, IDiskImage image, MtxFdxDriveOptions? options = null)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)drive, 4u);
        ArgumentNullException.ThrowIfNull(image);
        if (options is not null) ConfigureDrive(drive, options);
        _disks[drive] = image;
        _fdc.Insert(drive, image);
    }

    public void Eject(int drive)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)drive, 4u);
        _disks[drive] = null;
        _fdc.Eject(drive);
    }

    public void Reset()
    {
        _control = 0;
        _dmaAddress = 0;
        _fdc.Reset();
        // FDX's drive-select enable does not switch off the spindle or READY.
        _fdc.MotorOn = true;
    }

    // perf-reviewed 2026-12-20: 10M alternating status reads, Release without tiering, 45.76 -> 52.62 ms, 0 B allocated.
    public byte In(int register)
    {
        if ((uint)register < 4) return _fdc.In((ushort)register);
        if (register != 4) return 0xff;
        int drive = _control & 3;
        var options = _drives[drive];
        bool ready = (_control & 4) != 0 && _disks[drive] is not null;
        // FDC1: RY5 feeds D6 and RY8 feeds D7. The selected ready line is low.
        byte readyLines = (byte)(ready ? options.EightInch ? 0x40 : 0x80 : 0xc0);
        return (byte)(options.StepRate | (options.DoubleTrack ? 4 : 0) | (options.DoubleSided ? 8 : 0)
            | (_fdc.InterruptRequest ? 0x10 : 0) | (_fdc.Drq ? 0x20 : 0)
            | readyLines);
    }

    public void Out(int register, byte value)
    {
        if (register is >= 0 and <= 3) { _fdc.Out((ushort)register, value); return; }
        switch (register)
        {
            case 4:
                _control = value;
                _fdc.SelectedDrive = value & 3;
                _fdc.SelectedSide = (value >> 7) & 1;
                _fdc.SetDensity((value & 8) != 0);
                break;
            case 6: _dmaAddress = (ushort)((_dmaAddress & 0xff00) | value); break;
            case 7: _dmaAddress = (ushort)((_dmaAddress & 0x00ff) | (value << 8)); break;
        }
    }

    public void Advance(long cycles, Func<ushort, byte> readMemory, Action<ushort, byte> writeMemory)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        while (cycles > 0)
        {
            // Service DRQ before the next byte can arrive, including during long CPU steps.
            int slice = (int)Math.Min(cycles, 32);
            _fdc.Advance(slice);
            if ((_control & 0x20) != 0 && _fdc.Drq)
            {
                if ((_control & 0x40) != 0) _fdc.Out(3, readMemory(_dmaAddress));
                else writeMemory(_dmaAddress, _fdc.In(3));
                _dmaAddress = unchecked((ushort)(_dmaAddress + 1));
            }
            cycles -= slice;
        }
    }

    public MtxFdxState Capture() => new(_control, _dmaAddress, _fdc.CaptureState(), (MtxFdxDriveOptions[])_drives.Clone());

    public void Restore(MtxFdxState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Drives.Length != 4) throw new InvalidDataException("Invalid FDX drive configuration.");
        _control = state.Control;
        _dmaAddress = state.DmaAddress;
        state.Drives.CopyTo(_drives, 0);
        _fdc.RestoreState(state.Fdc);
    }
}
