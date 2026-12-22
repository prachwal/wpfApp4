using System.Numerics;

namespace WpfApp4.Emu.Music.AdLib;

// OPL2-specific synthesis derived from ymfm, Copyright (c) 2021 Aaron Giles.
// The BSD-3-Clause terms and pinned upstream revision are in ymfm-LICENSE.md.
// perf-reviewed 2026-12-22: nine-channel Release synthesis, best of five 28.7 -> 23.8 ms / 100k samples, 0 B.
public partial class AdLibOpl2
{
    private struct OperatorCache
    {
        public int Attack, Decay, SustainRate, Release, SustainLevel;
        public int Level, Wave, Flags, Fnum, Block, Multiple, PhaseStep;
    }

    private static readonly int[] KslRom = [0, 24, 32, 37, 40, 43, 45, 47, 48, 50, 51, 52, 53, 54, 55, 56];
    private static readonly int[] PmScale = [8, 4, 0, -4, -8, -4, 0, 4];
    private static readonly uint[] EgIncrement =
    [
        0, 0, 0x10101010, 0x10101010, 0x10101010, 0x10101010, 0x11101110, 0x11101110,
        0x10101010, 0x10111010, 0x11101110, 0x11111110, 0x10101010, 0x10111010, 0x11101110, 0x11111110,
        0x10101010, 0x10111010, 0x11101110, 0x11111110, 0x10101010, 0x10111010, 0x11101110, 0x11111110,
        0x10101010, 0x10111010, 0x11101110, 0x11111110, 0x10101010, 0x10111010, 0x11101110, 0x11111110,
        0x10101010, 0x10111010, 0x11101110, 0x11111110, 0x10101010, 0x10111010, 0x11101110, 0x11111110,
        0x10101010, 0x10111010, 0x11101110, 0x11111110, 0x10101010, 0x10111010, 0x11101110, 0x11111110,
        0x11111111, 0x21112111, 0x21212121, 0x22212221, 0x22222222, 0x42224222, 0x42424242, 0x44424442,
        0x44444444, 0x84448444, 0x84848484, 0x88848884, 0x88888888, 0x88888888, 0x88888888, 0x88888888
    ];

    internal double GenerateChipSample()
    {
        _nativeClocks++;
        if (_needsPrepare || _prepareCount++ >= 4096)
        {
            if (_needsPrepare) RefreshOperatorCache();
            PrepareKeys();
            _needsPrepare = false;
            _prepareCount = 0;
        }

        var amCounter = _tremoloCounter;
        _tremoloCounter = (_tremoloCounter + 1) % (210 * 64);
        var am = (amCounter < 105 * 64 ? amCounter : 210 * 64 + 63 - amCounter)
            >> (9 - 2 * ((_registers[0xBD] >> 7) & 1));
        var pm = PmScale[(_vibratoCounter >> 10) & 7] >> (1 ^ ((_registers[0xBD] >> 6) & 1));
        _vibratoCounter = (_vibratoCounter + 1) & 0x1FFF;
        _noise = (_noise << 1) & 0xFFFFFF;
        _noise |= ((_noise >> 23) ^ (_noise >> 9) ^ (_noise >> 8) ^ (_noise >> 1)) & 1;
        _envelopeCounter++;

        for (var channel = 0; channel < 9; channel++)
        {
            var mod = ModulatorOfChannel[channel];
            _feedback1[channel] = _feedback2[channel];
            _feedback2[channel] = _output[mod];
            ClockOperator(mod, pm);
            ClockOperator(mod + 3, pm);
        }

        var mixed = 0;
        var rhythm = Rhythm;
        var phaseSelect = 0;
        if (rhythm)
        {
            var hh = (int)(_phase[13] >> 10);
            var cym = (int)(_phase[17] >> 10);
            phaseSelect = (((hh >> 2) ^ (hh >> 7)) | (hh >> 3) | ((cym >> 5) ^ (cym >> 3))) & 1;
        }
        for (var channel = 0; channel < 9; channel++)
        {
            var mod = ModulatorOfChannel[channel];
            var car = mod + 3;
            if (rhythm && channel >= 7)
            {
                var noise = (int)((_noise >> 23) & 1);
                int value;
                if (channel == 7)
                {
                    var hhPhase = (phaseSelect << 9) | (0xD0 >> (2 * (noise ^ phaseSelect)));
                    var snarePhase = (0x100 << (int)((_phase[13] >> 18) & 1)) ^ (noise << 8);
                    value = (Volume(mod, hhPhase, am) >> 1) + (Volume(car, snarePhase, am) >> 1);
                }
                else value = (Volume(mod, (int)(_phase[mod] >> 10), am) >> 1)
                    + (Volume(car, 0x100 | (phaseSelect << 9), am) >> 1);
                mixed += Math.Clamp(value, -32768, 32767) * 2;
                continue;
            }
            var connection = _registers[0xC0 + channel];
            var feedback = (connection >> 1) & 7;
            var modulation = feedback == 0 ? 0 : (_feedback1[channel] + _feedback2[channel]) >> (10 - feedback);
            var op1 = _output[mod] = Volume(mod, (int)(_phase[mod] >> 10) + modulation, am);
            if (rhythm && channel == 6)
            {
                var opmod = (connection & 1) != 0 ? 0 : op1 >> 1;
                mixed += (Volume(car, (int)(_phase[car] >> 10) + opmod, am) >> 1) * 2;
            }
            else if ((connection & 1) != 0)
                mixed += Math.Clamp((_feedback2[channel] >> 1) + (Volume(car, (int)(_phase[car] >> 10), am) >> 1), -32768, 32767);
            else
                mixed += Volume(car, (int)(_phase[car] >> 10) + (_feedback2[channel] >> 1), am) >> 1;
        }
        return DacRoundTrip(mixed);
    }

    private void PrepareKeys()
    {
        for (var op = 0; op < 18; op++)
        {
            var keyed = _keyed[op] || _csmPending;
            if (_keyState[op] == keyed) continue;
            _keyState[op] = keyed;
            if (!keyed) { _state[op] = EgState.Release; continue; }
            if (_state[op] == EgState.Attack) continue;
            _state[op] = EgState.Attack;
            _phase[op] = 0;
            if (_operatorCache[op].Attack >= 62) _attenuation[op] = 0;
        }
        _csmPending = false;
    }

    private static int EffectiveRate(int rate, int keyScale) => rate == 0 ? 0 : Math.Min(63, rate * 4 + keyScale);

    private int KeyScaleRate(int channel, int offset)
    {
        var fnum = Fnum(channel);
        var keycode = (Block(channel) << 1) | ((fnum >> (9 - ((_registers[8] >> 6) & 1))) & 1);
        return (_registers[0x20 + offset] & 0x10) != 0 ? keycode : keycode >> 2;
    }

    private void RefreshOperatorCache()
    {
        for (var op = 0; op < 18; op++)
        {
            var offset = OperatorOffset[op];
            var channel = ChannelOfOperator[op];
            var reg20 = _registers[0x20 + offset];
            var reg40 = _registers[0x40 + offset];
            var reg60 = _registers[0x60 + offset];
            var reg80 = _registers[0x80 + offset];
            var fnum = Fnum(channel);
            var block = Block(channel);
            var ks = KeyScaleRate(channel, offset);
            var ksl = ((reg40 >> 6) & 1) * 2 | ((reg40 >> 7) & 1);
            var sustain = reg80 >> 4;
            var multiple = MultiplierTable[reg20 & 15];
            var release = EffectiveRate(reg80 & 15, ks);
            _operatorCache[op] = new OperatorCache
            {
                Attack = EffectiveRate(reg60 >> 4, ks), Decay = EffectiveRate(reg60 & 15, ks),
                SustainRate = (reg20 & 0x20) != 0 ? 0 : release, Release = release,
                SustainLevel = (sustain | ((sustain + 1) & 0x10)) << 5,
                Level = ((reg40 & 63) << 3) + (ksl == 0 ? 0 : Math.Max(0, KslRom[fnum >> 6] - 8 * (block ^ 7)) << ksl),
                Wave = (_registers[1] & 0x20) != 0 ? _registers[0xE0 + offset] & 3 : 0,
                Flags = reg20, Fnum = fnum, Block = block, Multiple = multiple,
                PhaseStep = ((fnum << block) * multiple) >> 1
            };
        }
    }

    private void ClockOperator(int op, int pm)
    {
        ref readonly var cache = ref _operatorCache[op];
        var state = _state[op];
        var attenuation = _attenuation[op];
        if (state == EgState.Attack && attenuation == 0) state = EgState.Decay;
        if (state == EgState.Decay && attenuation >= cache.SustainLevel) state = EgState.Sustain;
        var rate = state switch
        {
            EgState.Attack => cache.Attack,
            EgState.Decay => cache.Decay,
            EgState.Sustain => cache.SustainRate,
            _ => cache.Release
        };
        var shift = rate >> 2;
        var counter = _envelopeCounter << shift;
        if ((counter & 0x7FF) == 0)
        {
            var index = (int)((counter >> Math.Max(11, shift)) & 7);
            var increment = (int)((EgIncrement[rate] >> (4 * index)) & 15);
            if (state == EgState.Attack)
            {
                if (rate < 62) attenuation += (~attenuation * increment) >> 4;
            }
            else attenuation = Math.Min(0x3FF, attenuation + increment);
        }
        _state[op] = state;
        _attenuation[op] = attenuation;

        var step = cache.PhaseStep;
        if ((cache.Flags & 0x40) != 0)
        {
            var phaseFnum = ((cache.Fnum << 2) + ((pm * (cache.Fnum >> 7)) >> 1)) & 0xFFF;
            step = (((phaseFnum << cache.Block) >> 2) * cache.Multiple) >> 1;
        }
        _phase[op] = unchecked(_phase[op] + (uint)step);
    }

    private int Volume(int op, int phase, int am)
    {
        if (_attenuation[op] > 0x380) return 0;
        ref readonly var cache = ref _operatorCache[op];
        var level = _attenuation[op] + cache.Level;
        if ((cache.Flags & 0x80) != 0) level += am;
        level = Math.Min(level, 0x3FF);
        phase &= 0x3FF;
        var wave = cache.Wave;
        var negative = (phase & 0x200) != 0;
        var index = (phase & 0x100) != 0 ? ~phase & 0xFF : phase & 0xFF;
        var sin = Ym3812Tables.Sin[index];
        if (wave == 1 && negative) { sin = Ym3812Tables.Sin[0]; negative = false; }
        else if (wave == 2) negative = false;
        else if (wave == 3)
        {
            negative = false;
            if ((phase & 0x100) != 0) sin = Ym3812Tables.Sin[0];
        }
        var log = sin + (level << 2);
        var value = ((Ym3812Tables.Power[log & 0xFF] | 0x400) << 2) >> (log >> 8);
        return negative ? -value : value;
    }

    private static int DacRoundTrip(int value)
    {
        if (value is < -32768 or > 32767) return Math.Clamp(value, -32768, 32767);
        var scan = value ^ (value >> 31);
        var exponent = Math.Max(7 - BitOperations.LeadingZeroCount(unchecked((uint)scan << 17)), 1) - 1;
        return value & ~((1 << exponent) - 1);
    }
}
