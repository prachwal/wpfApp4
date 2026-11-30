using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Machines.ZxSpectrum;

namespace WpfApp4.Modules.ZxSpectrum.Services;

/// <summary>
/// The ZX Net: every session with the cable plugged in is on one line, like Spectrums chained by their network leads.
/// Each machine has a thread of its own, but the ROM's 40 T-state bit cells need the machines to run together. So the
/// one that asks for a frame first runs it for all of them, and the others then collect theirs.
/// </summary>
public sealed partial class ZxSpectrumEmulatorSession
{
    // A machine that has not asked for a frame this long is paused or off: the others no longer run it or hear it.
    internal const int NetPeerTimeoutMs = 250;

    // How many finished frames a machine may have waiting, when its loop lags behind a peer's.
    private const int MaxNetCredit = 2;

    private static readonly Lock NetSync = new(); // taken before any session's _sync
    private static readonly List<ZxSpectrumEmulatorSession> NetPlugged = []; // in plugging order, the order of locking
    private static readonly ZxNetCable NetCable = new();

    // The machine a debugger has stopped. While there is one, the others get no frames: they stand at the same moment
    // and move only when it is stepped. Running it again releases them.
    private static ZxSpectrumEmulatorSession? _netHolder;

    private ZxNetStation? _netStation;
    private long _netStationCycles;
    private long? _netAskedAt;
    private int _netCredit;
    private bool _netBreakpoint;
    private volatile bool _netCable;

    public bool IsNetCableAttached => _netCable;

    /// <summary>How many other machines have the cable plugged in.</summary>
    public int NetPeerCount
    {
        get
        {
            lock (NetSync)
            {
                return _netCable ? NetPlugged.Count - 1 : 0;
            }
        }
    }

    /// <summary>True while a debugger on another machine of the net keeps this one waiting.</summary>
    public bool IsNetHeldByAnother
    {
        get
        {
            lock (NetSync)
            {
                return _netCable && _netHolder is not null && _netHolder != this;
            }
        }
    }

    /// <summary>Lets the others go on when this machine is no longer being debugged (reset, power off).</summary>
    public void ReleaseNetHold()
    {
        lock (NetSync)
        {
            if (_netHolder == this)
            {
                _netHolder = null;
            }
        }
    }

    /// <summary>Plugs or unplugs the network lead. As on the real machine nothing is reset.</summary>
    /// <returns>False when there is no Interface 1 to plug it into.</returns>
    public bool SetNetCableAttached(bool attached)
    {
        lock (NetSync)
        lock (_sync)
        {
            if (attached && !IsInterface1ActiveUnsafe())
            {
                return false;
            }

            if (attached == _netCable)
            {
                return true;
            }

            _netCable = attached;
            _netCredit = 0;
            _netAskedAt = null;
            _netBreakpoint = false;
            if (attached)
            {
                NetPlugged.Add(this);
                _ = JoinCableUnsafe();
            }
            else
            {
                _ = NetPlugged.Remove(this);
                ReleaseNetHold();
                LeaveCableUnsafe();
            }

            return true;
        }
    }

    private void LeaveCableUnsafe()
    {
        if (_netStation is not null)
        {
            _netStation.Interface1.NetLine = null;
            _netStation = null;
        }
    }

    // A rebuilt or reset machine is a new station: its clock starts again.
    private ZxNetStation? JoinCableUnsafe()
    {
        if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? device) || device is not ZxBus { Interface1: { } interface1 })
        {
            LeaveCableUnsafe();
            return null;
        }

        if (_netStation is null || _netStation.Machine != _built.Machine || _netStation.Interface1 != interface1
            || _built.Machine.TotalCpuCycles < _netStationCycles)
        {
            LeaveCableUnsafe();
            _netStation = NetCable.Join(_built.Machine, interface1);
            interface1.NetLine = _netStation;
        }

        _netStationCycles = _built.Machine.TotalCpuCycles;
        return _netStation;
    }

    /// <summary>One frame of a machine on the net; true when it hit a breakpoint.</summary>
    private bool StepOnNet()
    {
        lock (NetSync)
        {
            long now = Environment.TickCount64;
            _netAskedAt = now;
            if (_netCredit > 0)
            {
                _netCredit--;
                bool hit = _netBreakpoint;
                _netBreakpoint = false;
                return hit;
            }

            if (_netHolder == this)
            {
                _netHolder = null; // its loop runs again after the debugger stopped it
            }
            else if (_netHolder is not null)
            {
                return false;
            }

            WithRunningPeers(now, RunTogether);

            bool own = _netBreakpoint;
            _netBreakpoint = false;
            return own;
        }
    }

    /// <summary>One instruction in the debugger, with the rest of the net brought to the same moment.</summary>
    private void StepInstructionOnNet()
    {
        lock (NetSync)
        {
            _netHolder = this;
            _netCredit = 0;
            _netBreakpoint = false;
            WithRunningPeers(Environment.TickCount64, sessions =>
            {
                List<(ZxSpectrumEmulatorSession Session, ZxNetStation Station)> onLine = JoinAll(sessions);
                if (onLine.FirstOrDefault(pair => pair.Session == this).Station is not { } own)
                {
                    _ = _built!.Machine.Run(1, CancellationToken.None);
                    TotalCycles = _built.Machine.TotalCpuCycles;
                    PublishFrameUnsafe();
                    return;
                }

                NetCable.Step(own, [.. onLine.Select(pair => pair.Station)]);
                foreach ((ZxSpectrumEmulatorSession session, _) in onLine)
                {
                    session.FinishNetRunUnsafe();
                }
            });
        }
    }

    // This machine and every plugged one whose loop is alive, locked in plugging order. Called with NetSync held.
    private void WithRunningPeers(long now, Action<List<ZxSpectrumEmulatorSession>> action)
    {
        List<ZxSpectrumEmulatorSession> running =
        [
            .. NetPlugged.Where(session => session == this || (session._netAskedAt is { } asked && now - asked < NetPeerTimeoutMs))
        ];
        foreach (ZxSpectrumEmulatorSession session in running)
        {
            session._sync.Enter();
        }

        try
        {
            action(running);
        }
        finally
        {
            foreach (ZxSpectrumEmulatorSession session in running)
            {
                session._sync.Exit();
            }
        }
    }

    private static List<(ZxSpectrumEmulatorSession Session, ZxNetStation Station)> JoinAll(List<ZxSpectrumEmulatorSession> sessions)
    {
        List<(ZxSpectrumEmulatorSession, ZxNetStation)> onLine = [];
        foreach (ZxSpectrumEmulatorSession session in sessions)
        {
            if (session._built is not null && session.JoinCableUnsafe() is { } station)
            {
                onLine.Add((session, station));
            }
        }

        return onLine;
    }

    private void FinishNetRunUnsafe()
    {
        _netStationCycles = _built!.Machine.TotalCpuCycles;
        TotalCycles = _netStationCycles;
        PublishFrameUnsafe();
    }

    // Called with every participant's lock held.
    private void RunTogether(List<ZxSpectrumEmulatorSession> sessions)
    {
        List<(ZxSpectrumEmulatorSession Session, ZxNetStation Station)> onLine = JoinAll(sessions);
        if (onLine.All(pair => pair.Session != this))
        {
            // The interface is not in this machine right now (model change): it runs on its own.
            _ = StepAloneUnsafe();
            return;
        }

        foreach ((ZxSpectrumEmulatorSession session, _) in onLine)
        {
            session.BreakpointHit = false;
        }

        double frame = SelectedModel.FrameTStates / (double)SelectedModel.ClockHz;
        Dictionary<ZxNetStation, ZxSpectrumEmulatorSession> owners = onLine.ToDictionary(pair => pair.Station, pair => pair.Session);
        NetCable.Run([.. onLine.Select(pair => pair.Station)], frame, station => owners[station].HitsBreakpointUnsafe());

        ZxSpectrumEmulatorSession? stopped = onLine.Select(pair => pair.Session).FirstOrDefault(session => session.BreakpointHit);
        foreach ((ZxSpectrumEmulatorSession session, _) in onLine)
        {
            session.FinishNetRunUnsafe();
            if (session == stopped)
            {
                // Its loop learns of the breakpoint with the next frame it gets, and only that one.
                _netHolder = session;
                session._netBreakpoint = true;
                session._netCredit = session == this ? 0 : 1;
            }
            else if (session != this && stopped is null)
            {
                session._netCredit = Math.Min(session._netCredit + 1, MaxNetCredit);
            }
        }
    }

    private bool HitsBreakpointUnsafe()
    {
        if (_breakpoints.Count == 0 || !TryGetBusAndCpuUnsafe(out _, out CpuZ80? cpu) || !_breakpoints.Contains((ushort)cpu!.ProgramCounter))
        {
            return false;
        }

        BreakpointHit = true;
        return true;
    }
}
