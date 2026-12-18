namespace WpfApp4.Emu.Cpu.Z80.CycleEngine;

public sealed partial class Z80Core
{
    private void TickCbOpcodeFetch(int tState)
    {
        _machineCycle = MachineCycle.OpcodeFetch;
        switch (tState)
        {
            case 0:
                if (TrackPins)
                {
                    LastAddress = _state.PC;
                    LastData = null;
                    LastPins = "----";
                }
                break;
            case 1:
                _cbOpcode = _bus.Read(_state.PC);
                StartM1Wait();
                _state.PC++;
                _instructionTStates = GetCbInstructionTStates(_cbOpcode);
                if (TrackPins)
                {
                    LastAddress = (ushort)(_state.PC - 1);
                    LastData = null;
                    LastPins = "r-m-";
                }
                break;
            case 2:
                if (TrackPins)
                {
                    LastAddress = _refreshAddress;
                    LastData = _cbOpcode;
                    LastPins = "----";
                }
                break;
            default:
                if (TrackPins)
                {
                    LastAddress = _refreshAddress;
                    LastData = null;
                    LastPins = "----";
                }
                _state.R = (byte)((_state.R + 1) & 0x7F);
                PrepareCbCycle();
                break;
        }
    }

    private static int GetCbInstructionTStates(byte opcode)
    {
        if ((opcode & 7) != 6)
        {
            return 8;
        }

        return (opcode >> 6) == 1 ? 12 : 15;
    }

    private void PrepareCbCycle()
    {
        if ((_cbOpcode & 7) == 6)
        {
            StartRead(HlAddress(), ReadPurpose.CbOperand);
        }
    }

    private void TickEdOpcodeFetch(int tState)
    {
        _machineCycle = MachineCycle.OpcodeFetch;
        switch (tState)
        {
            case 0:
                if (TrackPins)
                {
                    LastAddress = _state.PC;
                    LastData = null;
                    LastPins = "----";
                }
                break;
            case 1:
                _edOpcode = _bus.Read(_state.PC);
                StartM1Wait();
                _state.PC++;
                _instructionTStates = GetEdInstructionTStates(_edOpcode);
                if (TrackPins)
                {
                    LastAddress = (ushort)(_state.PC - 1);
                    LastData = null;
                    LastPins = "r-m-";
                }
                break;
            case 2:
                if (TrackPins)
                {
                    LastAddress = _refreshAddress;
                    LastData = _edOpcode;
                    LastPins = "----";
                }
                break;
            default:
                if (TrackPins)
                {
                    LastAddress = _refreshAddress;
                    LastData = null;
                    LastPins = "----";
                }
                _state.R = (byte)((_state.R + 1) & 0x7F);
                PrepareEdCycle();
                break;
        }
    }
}
