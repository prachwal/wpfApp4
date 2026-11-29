namespace WpfApp4.Emu.Machines.Pet;

/// <summary>Stateful SuperPET 6702 dongle model, following the VICE PET implementation.</summary>
public sealed class SuperPetDongle6702
{
    private const byte InitialValue = 0xD6;
    private static readonly int[] LeftmostBits = [32, 4, 64, 128, 1, 4, 16, 2];
    private readonly int[] _shiftRegisters = new int[8];
    private byte _value;
    private byte _previousOddInput;
    private bool _wantsOddInput;

    public SuperPetDongle6702() => Reset();

    public byte Read() => _value;

    public void Write(byte input)
    {
        if ((input & 1) != (_wantsOddInput ? 1 : 0)) return;

        if (_wantsOddInput)
        {
            var changedBits = _previousOddInput ^ input;
            var output = _value;
            var outputMask = 0x80;

            for (var index = 7; index >= 0; index--, outputMask >>= 1)
            {
                var leftmost = LeftmostBits[index];
                if ((changedBits & outputMask) != 0)
                    _shiftRegisters[index] ^= leftmost;

                if ((_shiftRegisters[index] & 1) != 0)
                {
                    output ^= (byte)outputMask;
                    _shiftRegisters[index] |= leftmost << 1;
                }

                _shiftRegisters[index] >>= 1;
            }

            _previousOddInput = input;
            _value = output;
        }

        _wantsOddInput = !_wantsOddInput;
    }

    public SuperPetDongleState CaptureState() => new([.. _shiftRegisters], _value, _previousOddInput, _wantsOddInput);

    public void RestoreState(SuperPetDongleState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ShiftRegisters is not { Length: 8 }) throw new ArgumentException("Nieprawidłowy stan układu 6702.", nameof(state));
        state.ShiftRegisters.CopyTo(_shiftRegisters, 0);
        (_value, _previousOddInput, _wantsOddInput) = (state.Value, state.PreviousOddInput, state.WantsOddInput);
    }

    public void Reset()
    {
        for (var index = 0; index < _shiftRegisters.Length; index++)
            _shiftRegisters[index] = ((InitialValue | 1) & (1 << index)) != 0 ? LeftmostBits[index] : 0;

        _value = InitialValue;
        _previousOddInput = 1;
        _wantsOddInput = false;
    }
}

public sealed record SuperPetDongleState(int[] ShiftRegisters, byte Value, byte PreviousOddInput, bool WantsOddInput);
