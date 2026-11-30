using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>The ZX Net as an Interface 1 sees it. The line is active while any station drives it.</summary>
public interface IZxNetLine
{
    /// <summary>The line at this station's present moment.</summary>
    bool IsActive { get; }

    void Drive(bool active);
}

/// <summary>
/// One station on the cable: a machine and the moments at which its Interface 1 started or stopped driving the line.
/// Time on the net is seconds, so machines with slightly different clocks (48K and 128K) share it.
/// </summary>
public sealed class ZxNetStation : IZxNetLine
{
    // Enough for the one instruction by which stations that run together can be apart.
    private const int History = 16;

    private readonly (double Time, bool Active)[] _changes = new (double, bool)[History];
    private int _newest;
    private double _baseTime;
    private long _baseCycles;

    internal ZxNetStation(ZxNetCable cable, Machine machine, ZxInterface1 interface1)
    {
        Cable = cable;
        Machine = machine;
        Interface1 = interface1;
        _baseCycles = machine.TotalCpuCycles;
        Array.Fill(_changes, (double.NegativeInfinity, false));
    }

    public ZxNetCable Cable { get; }

    public Machine Machine { get; }

    public ZxInterface1 Interface1 { get; }

    /// <summary>Where this machine is on the net's time line.</summary>
    public double Now => _baseTime + ((Machine.TotalCpuCycles - _baseCycles) / (double)Machine.Timing.CpuClockHz);

    public bool IsActive => Cable.IsActiveAt(Now);

    public void Drive(bool active)
    {
        if (active == _changes[_newest].Active)
        {
            return;
        }

        double now = Now;
        _newest = (_newest + 1) % History;
        _changes[_newest] = (now, active);
    }

    internal bool DrivesAt(double time)
    {
        for (int back = 0; back < History; back++)
        {
            (double changed, bool active) = _changes[(_newest - back + History) % History];
            if (changed <= time)
            {
                return active;
            }
        }

        return false;
    }

    /// <summary>Puts a station that was not running back at the net's present; what it drove before is kept.</summary>
    internal void MoveTo(double time)
    {
        _baseTime = time;
        _baseCycles = Machine.TotalCpuCycles;
    }
}

/// <summary>
/// The cable that joins the Interface 1 network sockets of several machines. The Interface 1 ROM sends and receives
/// by software with 40 T-state bit cells, so joined machines must run together: <see cref="Run"/> always steps the
/// one that is behind, one instruction at a time. Not thread safe: the caller owns the machines while it runs.
/// </summary>
public sealed class ZxNetCable
{
    // A station further behind than this was not running (paused, just plugged in); it does not replay the gap.
    private const double MaxLagSeconds = 0.001;

    private const int MaxSteppedWait = 100_000;

    private readonly List<ZxNetStation> _running = [];

    public ZxNetStation Join(Machine machine, ZxInterface1 interface1)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(interface1);
        return new ZxNetStation(this, machine, interface1);
    }

    /// <summary>The wired line: active while any station that is running drives it.</summary>
    internal bool IsActiveAt(double time)
    {
        foreach (ZxNetStation station in _running)
        {
            if (station.DrivesAt(time))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Runs the stations together for <paramref name="seconds"/> of machine time. Stations left out are not on the
    /// line meanwhile, as a machine that is switched off. <paramref name="stop"/> is asked after each instruction;
    /// true (a breakpoint) ends the run for all of them, so that they stand at the same moment.
    /// </summary>
    public void Run(IReadOnlyList<ZxNetStation> stations, double seconds, Func<ZxNetStation, bool>? stop = null)
    {
        ArgumentNullException.ThrowIfNull(stations);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds);
        if (stations.Count == 0)
        {
            return;
        }

        double end = Align(stations) + seconds;
        List<ZxNetStation> pending = [.. stations];
        while (pending.Count > 0)
        {
            ZxNetStation next = pending[0];
            double earliest = next.Now;
            for (int i = 1; i < pending.Count; i++)
            {
                double now = pending[i].Now;
                if (now < earliest)
                {
                    (next, earliest) = (pending[i], now);
                }
            }

            if (earliest >= end)
            {
                break;
            }

            if (Holds(next))
            {
                continue;
            }

            if (next.Machine.RunInstruction() <= 0)
            {
                _ = pending.Remove(next);
            }
            else if (stop?.Invoke(next) == true)
            {
                return;
            }
        }
    }

    /// <summary>
    /// One instruction of <paramref name="target"/> for a debugger, with the other stations run up to the same moment,
    /// before it so that it reads the line as it is then, and after it.
    /// </summary>
    public void Step(ZxNetStation target, IReadOnlyList<ZxNetStation> stations)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(stations);
        _ = Align(stations);
        List<ZxNetStation> others = [.. stations.Where(station => station != target)];
        CatchUp(others, target.Now);

        // A WAIT that nobody releases would hold a real machine for good; the debugger gets the instruction after a while.
        for (int held = 0; held < MaxSteppedWait && Holds(target); held++)
        {
            CatchUp(others, target.Now);
        }

        target.Interface1.EndNetWait();
        _ = target.Machine.RunInstruction();
        CatchUp(others, target.Now);
    }

    private double Align(IReadOnlyList<ZxNetStation> stations)
    {
        double start = stations.Max(station => station.Now);
        foreach (ZxNetStation station in stations)
        {
            if (start - station.Now > MaxLagSeconds)
            {
                station.MoveTo(start);
            }
        }

        _running.Clear();
        _running.AddRange(stations);
        return start;
    }

    // True while WAIT keeps the processor held, after letting one T-state pass.
    private static bool Holds(ZxNetStation station)
    {
        if (station.Interface1.IsWaitingForNet && station.IsActive)
        {
            station.Machine.Idle(1); // time goes on
            return true;
        }

        station.Interface1.EndNetWait();
        return false;
    }

    // Always the one furthest behind first, as in Run.
    private static void CatchUp(List<ZxNetStation> stations, double time)
    {
        while (stations.Count > 0)
        {
            ZxNetStation behind = stations.MinBy(station => station.Now)!;
            if (behind.Now >= time || (!Holds(behind) && behind.Machine.RunInstruction() <= 0))
            {
                return;
            }
        }
    }
}
