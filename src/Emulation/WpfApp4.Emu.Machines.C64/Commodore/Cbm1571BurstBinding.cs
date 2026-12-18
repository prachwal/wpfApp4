using WpfApp4.Emu.Devices.Cia;

namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>Connects the host's fast serial CIA to the 1571 CIA through the drive's direction switch.</summary>
public sealed class Cbm1571BurstBinding : IDisposable
{
    private readonly Cia6526 _host;
    private readonly Cbm1571DriveMachine _drive;
    private readonly Func<bool> _hostOutput;
    private bool _driveOutput, _disposed;

    public Cbm1571BurstBinding(Cia6526 host, Cbm1571DriveMachine drive, Func<bool> hostOutput)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(drive);
        ArgumentNullException.ThrowIfNull(hostOutput);
        _host = host;
        _drive = drive;
        _hostOutput = hostOutput;
        _host.SerialOutputChanged += HostData;
        _host.CntOutputChanged += HostClock;
        _drive.Cia.SerialOutputChanged += DriveData;
        _drive.Cia.CntOutputChanged += DriveClock;
        _drive.Via1.PortAOutputChanged += DirectionChanged;
        DirectionChanged(_drive.Via1.PortAOutput);
    }

    public void Synchronize() => DirectionChanged(_drive.Via1.PortAOutput);

    private void DirectionChanged(byte output)
    {
        _driveOutput = (output & 2) != 0;
        if (!_hostOutput())
        {
            _host.SetSerialPin(!_driveOutput || _drive.Cia.SerialOutputLevel);
            _host.SynchronizeCntPin(!_driveOutput || _drive.Cia.CntOutputLevel);
        }
        if (!_driveOutput)
        {
            _drive.Cia.SetSerialPin(!_hostOutput() || _host.SerialOutputLevel);
            _drive.Cia.SynchronizeCntPin(!_hostOutput() || _host.CntOutputLevel);
        }
    }

    private void HostData(bool high) { if (!_driveOutput && _hostOutput()) _drive.Cia.SetSerialPin(high); }
    private void HostClock(bool high) { if (!_driveOutput && _hostOutput()) _drive.Cia.SetCntPin(high); }
    private void DriveData(bool high) { if (_driveOutput && !_hostOutput()) _host.SetSerialPin(high); }
    private void DriveClock(bool high) { if (_driveOutput && !_hostOutput()) _host.SetCntPin(high); }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.SerialOutputChanged -= HostData;
        _host.CntOutputChanged -= HostClock;
        _drive.Cia.SerialOutputChanged -= DriveData;
        _drive.Cia.CntOutputChanged -= DriveClock;
        _drive.Via1.PortAOutputChanged -= DirectionChanged;
    }
}
