using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Runtime.Debugging;

public sealed class TraceBuffer : IMachineObserver
{
    private readonly object _gate = new();
    private readonly TraceSlot[] _traces;
    private int _nextIndex;
    private int _count;

    public TraceBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _traces = new TraceSlot[capacity];
        for (var index = 0; index < _traces.Length; index++)
        {
            _traces[index] = new TraceSlot();
        }
    }

    public void OnStep(in StepTrace trace)
    {
        lock (_gate)
        {
            var current = _traces[_nextIndex];
            if (current.RegistersBefore.Length != trace.RegistersBefore.Length || current.RegistersAfter.Length != trace.RegistersAfter.Length)
            {
                current.RegistersBefore = new uint[trace.RegistersBefore.Length];
                current.RegistersAfter = new uint[trace.RegistersAfter.Length];
            }

            trace.RegistersBefore.CopyTo(current.RegistersBefore, 0);
            trace.RegistersAfter.CopyTo(current.RegistersAfter, 0);
            current.Pc = trace.Pc;
            current.CycleBefore = trace.CycleBefore;
            current.Cycles = trace.Cycles;
            _nextIndex = (_nextIndex + 1) % _traces.Length;
            _count = Math.Min(_count + 1, _traces.Length);
        }
    }

    public IReadOnlyList<StepTrace> Snapshot()
    {
        lock (_gate)
        {
            var snapshot = new StepTrace[_count];
            var firstIndex = (_nextIndex - _count + _traces.Length) % _traces.Length;
            for (var index = 0; index < _count; index++)
            {
                var trace = _traces[(firstIndex + index) % _traces.Length];
                snapshot[index] = new StepTrace(trace.Pc, trace.CycleBefore, trace.Cycles,
                    (uint[])trace.RegistersBefore.Clone(), (uint[])trace.RegistersAfter.Clone());
            }
            return snapshot;
        }
    }

    private sealed class TraceSlot
    {
        public uint Pc { get; set; }

        public long CycleBefore { get; set; }

        public int Cycles { get; set; }

        public uint[] RegistersBefore { get; set; } = [];

        public uint[] RegistersAfter { get; set; } = [];
    }
}
