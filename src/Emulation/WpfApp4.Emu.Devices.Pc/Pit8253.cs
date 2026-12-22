using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

// perf-reviewed 2026-12-02: delegaty notyfikacji tworzone raz w konstruktorze (lambda w pętli Advance alokowała w źródle wpf-app); Advance 10 M taktów = 0 B, 0,1 ms w Release (PcChipPerformanceTests). Przed/po: nie mierzono różnicy, kod bez zmian poza przestrzenią nazw.
public sealed class Pit8253 : IPortMapped
{
    public const int InputClockDivider = 4;
    private readonly Channel[] _channels = [new(), new(), new()];
    private long _clockRemainder;
    // One delegate per channel, created once: a lambda inside the Advance loop allocated on every call (the hot path).
    private readonly Action<bool>[] _notifiers;

    public Pit8253() => _notifiers = [output => NotifyOutputChanged(0, output), output => NotifyOutputChanged(1, output), output => NotifyOutputChanged(2, output)];

    public string Name => "Intel 8253 PIT";
    public bool Channel0Output => _channels[0].Output;
    public bool Channel2Output => _channels[2].Output;

    public bool GetOutput(int channel) => GetChannel(channel).Output;

    public int GetMode(int channel) => GetChannel(channel).Mode;

    /// <summary>Tryb kanału 2 (0–5), np. 3 = fala prostokątna z BEEP-a BIOS-u.</summary>
    public int Channel2Mode => _channels[2].Mode;

    /// <summary>Dzielnik zegara 1,193182 MHz zaprogramowany w kanale 2 (0 w rejestrze = 65536).</summary>
    public int Channel2Divisor => _channels[2].Divisor;

    /// <summary>Czy kanał 2 liczy (zaprogramowany i bramka otwarta).</summary>
    public bool Channel2Running => _channels[2].IsRunning;

    /// <summary>Przeładowanie (dzielnik) kanału: używane przez model odświeżania DRAM (kanał 1 w IBM PC).</summary>
    public int GetDivisor(int channel) => GetChannel(channel).Divisor;

    /// <summary>Czy kanał odlicza (został zaprogramowany i uruchomiony).</summary>
    public bool IsChannelRunning(int channel) => GetChannel(channel).IsRunning;
    public event Action<bool>? Channel0OutputChanged;
    public event Action<int, bool>? ChannelOutputChanged;

    public byte In(ushort port)
    {
        var channel = port & 3;
        return channel < 3 ? _channels[channel].Read() : (byte)0xFF;
    }

    public void SetGate(int channel, bool enabled)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, _channels.Length);
        _channels[channel].SetGate(enabled);
    }

    private Channel GetChannel(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, _channels.Length);
        return _channels[channel];
    }

    public void Out(ushort port, byte value)
    {
        var channel = port & 3;
        if (channel < 3)
        {
            _channels[channel].Write(value);
            return;
        }

        var index = (value >> 6) & 3;
        if (index < 3)
        {
            var access = (value >> 4) & 3;
            if (access == 0)
            {
                _channels[index].LatchCount();
                return;
            }
            var mode = (value >> 1) & 7;
            if (mode is 6 or 7) mode -= 4;
            _channels[index].Configure(access, mode, (value & 1) != 0, output =>
            {
                NotifyOutputChanged(index, output);
            });
        }
    }

    /// <summary>Migawka trzech kanałów i reszty zegara do zapisu stanu.</summary>
    public Pit8253State CaptureState()
    {
        var channels = new Pit8253ChannelState[_channels.Length];
        for (var index = 0; index < _channels.Length; index++) channels[index] = _channels[index].CaptureState();
        return new Pit8253State(_clockRemainder, channels);
    }

    /// <summary>
    /// Przywraca stan z <see cref="CaptureState"/>. Kanały dostają z powrotem powiadamianie o wyjściu (jak po <c>Configure</c>),
    /// inaczej przerwanie zegara z kanału 0 nie dotarłoby do PIC po wczytaniu.
    /// </summary>
    public void RestoreState(Pit8253State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Channels.Length != _channels.Length) throw new System.IO.InvalidDataException("Stan PIT: zła liczba kanałów.");
        _clockRemainder = state.ClockRemainder;
        for (var index = 0; index < _channels.Length; index++) _channels[index].RestoreState(state.Channels[index], _notifiers[index]);
    }

    public void Reset()
    {
        _clockRemainder = 0;
        foreach (var channel in _channels) channel.Reset();
    }

    public void Advance(long cycles) => Advance(cycles, null);

    /// <summary>Przesuwa PIT i przekazuje chwile zmian OUT2 do toru głośniczka.</summary>
    public void Advance(long cycles, PcSpeakerSound? sound)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        var firstTick = InputClockDivider - _clockRemainder;
        var ticks = cycles / InputClockDivider;
        var remainder = _clockRemainder + cycles % InputClockDivider;
        if (remainder >= InputClockDivider)
        {
            ticks++;
            remainder -= InputClockDivider;
        }
        _clockRemainder = remainder;
        long lastEdge = 0;
        if (ticks > 0)
        {
            _channels[0].Advance(ticks, _notifiers[0]);
            _channels[1].Advance(ticks, _notifiers[1]);
            lastEdge = _channels[2].Advance(ticks, _notifiers[2], sound is { DataEnabled: true } ? sound : null, firstTick);
        }
        sound?.AdvanceLevel(cycles - lastEdge, _channels[2].Output);
    }

    private void NotifyOutputChanged(int channel, bool output)
    {
        ChannelOutputChanged?.Invoke(channel, output);
        if (channel == 0) Channel0OutputChanged?.Invoke(output);
    }

    private sealed class Channel
    {
        private int _accessMode = 3;
        private int _mode = 3;
        private bool _writeHighNext;
        private bool _readHighNext;
        private bool _countLatched;
        private ushort _latchedCount;
        private ushort _reload;
        private ushort _writeValue;
        private ushort _pendingReload;
        private bool _hasPendingReload;
        private int _remaining;
        private bool _running;
        private bool _gate = true;
        private bool _loaded;
        private bool _bcd;
        private Action<bool> _outputChanged = static _ => { };

        public bool Output { get; private set; }

        public Pit8253ChannelState CaptureState() => new(_accessMode, _mode, _writeHighNext, _readHighNext, _countLatched,
            _latchedCount, _reload, _writeValue, _pendingReload, _hasPendingReload, _remaining, _running, _gate, _loaded, _bcd, Output);

        public void RestoreState(Pit8253ChannelState state, Action<bool> outputChanged)
        {
            _accessMode = state.AccessMode;
            _mode = state.Mode;
            _writeHighNext = state.WriteHighNext;
            _readHighNext = state.ReadHighNext;
            _countLatched = state.CountLatched;
            _latchedCount = state.LatchedCount;
            _reload = state.Reload;
            _writeValue = state.WriteValue;
            _pendingReload = state.PendingReload;
            _hasPendingReload = state.HasPendingReload;
            _remaining = state.Remaining;
            _running = state.Running;
            _gate = state.Gate;
            _loaded = state.Loaded;
            _bcd = state.Bcd;
            Output = state.Output;
            _outputChanged = outputChanged;
        }

        // Wewnętrzne 6/7/8 to jednotaktowe stany impulsu trybów 2/5/4; na zewnątrz pokazujemy tryb programowy.
        public int Mode => _mode switch { 6 => 2, 7 => 5, 8 => 4, _ => _mode };
        public int Divisor => CountValue(_hasPendingReload ? _pendingReload : _reload);
        public bool IsRunning => _running;

        public void Configure(int accessMode, int mode, bool bcd, Action<bool> outputChanged)
        {
            _outputChanged = outputChanged;
            _accessMode = accessMode;
            _mode = mode;
            _bcd = bcd;
            _writeHighNext = false;
            _readHighNext = false;
            _countLatched = false;
            _hasPendingReload = false;
            _loaded = false;
            _running = false;
            SetOutput(mode is 1 or 2 or 3 or 4 or 5, outputChanged);
        }

        public void SetGate(bool enabled)
        {
            if (_gate == enabled) return;
            var rising = enabled;
            _gate = enabled;

            if (_mode is 1 or 5)
            {
                if (rising && _loaded)
                {
                    _remaining = CountValue(_reload);
                    _running = true;
                    SetOutput(_mode == 5, _outputChanged);
                }
                return;
            }

            if (_mode == 0)
            {
                _running = enabled && _loaded;
                return;
            }

            if (_mode == 4)
            {
                _running = enabled && _loaded;
                return;
            }

            if (_mode is not (2 or 3 or 6)) return;
            if (!enabled)
            {
                if (_hasPendingReload)
                {
                    _reload = _pendingReload;
                    _hasPendingReload = false;
                }
                if (_mode == 6) _mode = 2;
                _running = false;
                SetOutput(true, _outputChanged);
                return;
            }

            if (!_loaded) return;
            if (_mode == 6) _mode = 2;
            _remaining = _mode == 2
                ? PeriodicCount(_reload)
                : (PeriodicCount(_reload) + 1) / 2;
            _running = true;
            SetOutput(true, _outputChanged);
        }

        public void LatchCount()
        {
            if (_countLatched) return;
            _latchedCount = CurrentCount();
            _countLatched = true;
        }

        public void Write(byte value)
        {
            switch (_accessMode)
            {
                case 1: Load(value); break;
                case 2: Load((ushort)(value << 8)); break;
                case 3:
                    if (!_writeHighNext)
                    {
                        _writeValue = (ushort)((_writeValue & 0xFF00) | value);
                        _writeHighNext = true;
                        if (_mode == 0) _running = false;
                    }
                    else
                    {
                        _writeValue = (ushort)((_writeValue & 0x00FF) | (value << 8));
                        Load(_writeValue);
                        _writeHighNext = false;
                    }
                    break;
            }
        }

        public byte Read()
        {
            var count = _countLatched ? _latchedCount : CurrentCount();
            if (_accessMode == 1)
            {
                _countLatched = false;
                return (byte)count;
            }
            if (_accessMode == 2)
            {
                _countLatched = false;
                return (byte)(count >> 8);
            }
            var value = _readHighNext ? (byte)(count >> 8) : (byte)count;
            _readHighNext = !_readHighNext;
            if (!_readHighNext) _countLatched = false;
            return value;
        }

        public long Advance(long ticks, Action<bool> outputChanged, PcSpeakerSound? sound = null, long firstTick = 0)
        {
            if (!_running) return 0;
            var initialTicks = ticks;
            long lastEdge = 0;
            while (ticks > 0 && _running)
            {
                var step = (int)Math.Min(ticks, _remaining);
                _remaining -= step;
                ticks -= step;
                if (_remaining != 0) continue;

                if (sound is not null)
                {
                    var edge = firstTick + (initialTicks - ticks - 1) * InputClockDivider;
                    sound.AdvanceLevel(edge - lastEdge, Output);
                    lastEdge = edge;
                }

                switch (_mode)
                {
                    case 0:
                        SetOutput(true, outputChanged);
                        _remaining = CountValue(0);
                        break;
                    case 1:
                        SetOutput(true, outputChanged);
                        _running = false;
                        break;
                    case 4:
                    case 5:
                        SetOutput(false, outputChanged);
                        _remaining = 1;
                        _mode = _mode == 5 ? 7 : 8;
                        break;
                    case 8:
                    case 7:
                        SetOutput(true, outputChanged);
                        _running = false;
                        _mode = _mode == 7 ? 5 : 4;
                        break;
                    case 2:
                        SetOutput(false, outputChanged);
                        _remaining = 1;
                        _mode = 6;
                        break;
                    case 6:
                        SetOutput(true, outputChanged);
                        if (_hasPendingReload)
                        {
                            _reload = _pendingReload;
                            _hasPendingReload = false;
                        }
                        _remaining = Math.Max(1, PeriodicCount(_reload) - 1);
                        _mode = 2;
                        break;
                    case 3:
                        var nextOutput = !Output;
                        if (_hasPendingReload)
                        {
                            _reload = _pendingReload;
                            _hasPendingReload = false;
                        }
                        _remaining = nextOutput
                            ? (PeriodicCount(_reload) + 1) / 2
                            : Math.Max(1, PeriodicCount(_reload) / 2);
                        SetOutput(nextOutput, outputChanged);
                        break;
                }
            }
            return lastEdge;
        }

        public void Reset()
        {
            _accessMode = 3;
            _mode = 3;
            _writeHighNext = _readHighNext = _running = false;
            _countLatched = false;
            _bcd = false;
            _reload = 0;
            _writeValue = _pendingReload = 0;
            _hasPendingReload = false;
            _remaining = 0;
            Output = false;
            _gate = true;
            _loaded = false;
        }

        private void Load(ushort value)
        {
            if (_mode == 3 && value == 1) value = 0;

            if (_mode is 2 or 3 or 6 && _running)
            {
                _pendingReload = value;
                _hasPendingReload = true;
                return;
            }

            _reload = value;
            _hasPendingReload = false;
            _loaded = true;
            _remaining = _mode switch
            {
                2 => PeriodicCount(value),
                3 => (PeriodicCount(value) + 1) / 2,
                _ => CountValue(value)
            };
            _running = _gate && _mode is 0 or 2 or 3 or 4;
            SetOutput(_mode is 1 or 2 or 3 or 4 or 5, _outputChanged);
            if (_mode == 1) _running = false;
            if (_mode == 5) _running = false;
        }

        private void SetOutput(bool value, Action<bool> outputChanged)
        {
            if (Output == value) return;
            Output = value;
            outputChanged(value);
        }

        // Wartość 0 oznacza pełny zakres: 65536 binarnie, 10000 w BCD (0000 = 10000).
        private int CountValue(ushort value) => value == 0 ? (_bcd ? 10000 : 65536) : _bcd ? BcdToInt(value) : value;
        private int PeriodicCount(ushort value) => Math.Max(2, CountValue(value));

        private ushort CurrentCount() => ToRaw(DecimalCount());

        // Stan licznika jako liczba dziesiętna/binarna; ToRaw koduje ją do formatu słowa (BCD lub binarnie).
        private int DecimalCount()
        {
            if (_mode == 3 && _running)
            {
                var count = PeriodicCount(_reload);
                var phaseLength = Output ? (count + 1) / 2 : count / 2;
                var elapsed = phaseLength - _remaining;
                if ((count & 1) == 0) return count - elapsed * 2;

                // The 8253 has a distinct odd-count sequence: first high-phase tick decrements
                // by one; the low phase reloads N and its first tick decrements by three.
                return Output
                    ? count - Math.Max(0, elapsed * 2 - 1)
                    : count - (elapsed == 0 ? 0 : elapsed * 2 + 1);
            }
            if (_mode == 6 && _running)
                return 1;
            return _remaining;
        }

        private ushort ToRaw(int count)
        {
            if (!_bcd) return (ushort)(count & 0xFFFF);
            count %= 10000;
            return (ushort)(((count / 1000) << 12) | (((count / 100) % 10) << 8) | (((count / 10) % 10) << 4) | (count % 10));
        }

        private static int BcdToInt(ushort value) => ((value >> 12) & 15) * 1000 + ((value >> 8) & 15) * 100 + ((value >> 4) & 15) * 10 + (value & 15);
    }
}
