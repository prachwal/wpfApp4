namespace WpfApp4.Emu.Machines.BbcMicro;

// A shared half-duplex clock. Each edge samples every transmitter before delivering the bit.
public sealed class BbcEconetNetwork
{
    private readonly Lock _sync = new();
    private readonly List<BbcMc6854> _stations = [];
    private readonly Dictionary<BbcMc6854, (byte Id, long Cycles)> _times = [];
    private long _clockCycles;
    private bool _clockEnabled;

    public bool ClockEnabled
    {
        get { lock (_sync) return _clockEnabled; }
        set
        {
            lock (_sync)
            {
                _clockEnabled = value;
                foreach (BbcMc6854 station in _stations) station.ClockPresent = value;
            }
        }
    }

    public byte Connect(BbcMc6854 station, byte? requestedId = null)
    {
        ArgumentNullException.ThrowIfNull(station);
        lock (_sync)
        {
            if (_times.TryGetValue(station, out var existing)) return existing.Id;
            int id = requestedId ?? 1;
            if (requestedId is null)
                while (_times.Values.Any(s => s.Id == id) && id < 255) id++;
            if (id is < 1 or > 254 || _times.Values.Any(s => s.Id == id))
                throw new InvalidOperationException("Econet station number is unavailable.");
            _stations.Add(station);
            _times.Add(station, ((byte)id, _clockCycles));
            station.ClockPresent = _clockEnabled;
            return (byte)id;
        }
    }

    public void Disconnect(BbcMc6854 station)
    {
        lock (_sync)
        {
            if (_stations.Remove(station)) { _times.Remove(station); station.ClockPresent = false; }
        }
    }

    public void Advance(BbcMc6854 station, long hostCycles)
    {
        lock (_sync)
        {
            if (!_times.TryGetValue(station, out var time)) return;
            long cycles = time.Cycles + hostCycles;
            _times[station] = (time.Id, cycles);
            while (_clockEnabled && cycles >= _clockCycles + 10)
            {
                _clockCycles += 10; // 200 kHz network clock, 2 MHz host
                Clock();
            }
        }
    }

    public void Clock()
    {
        lock (_sync)
        {
            if (!_clockEnabled) return;
            BbcMc6854? sender = null;
            int? bit = null;
            int senders = 0;
            foreach (BbcMc6854 station in _stations)
            {
                int? output = station.TransmitBit();
                if (output is null) continue;
                sender = station; bit = output; senders++;
            }
            if (senders > 1)
            {
                foreach (BbcMc6854 station in _stations) station.Collision();
                return;
            }
            if (bit is not null)
                foreach (BbcMc6854 station in _stations)
                    if (station != sender) station.ReceiveBit(bit.Value);
        }
    }
}
