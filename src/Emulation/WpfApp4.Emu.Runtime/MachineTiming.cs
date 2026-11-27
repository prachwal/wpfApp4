namespace WpfApp4.Emu.Runtime;

public readonly record struct MachineTiming
{
    /// <param name="cpuClockHz">Zegar CPU: tyle cykli na sekundę czasu emulowanego.</param>
    /// <param name="deviceClockHz">Zegar, od którego liczą urządzenia (null = zegar CPU). Gdy CPU przyspieszono lub spowolniono, urządzenia dostają takty przeliczone na ten zegar i zachowują prawdziwe tempo.</param>
    public MachineTiming(long cpuClockHz, long? deviceClockHz = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuClockHz);
        if (deviceClockHz is <= 0) throw new ArgumentOutOfRangeException(nameof(deviceClockHz));
        CpuClockHz = cpuClockHz;
        DeviceClockHz = deviceClockHz ?? cpuClockHz;
    }

    public long CpuClockHz { get; }

    public long DeviceClockHz { get; }
}
