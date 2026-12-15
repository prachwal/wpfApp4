using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Machines.Pc;

public sealed record PcSerialBusState(Uart8250State? Com1, int? Com1Irq, Uart8250State? Com2, int? Com2Irq,
    bool MouseOnCom2, MicrosoftSerialMouseState? Mouse);

internal sealed class PcSerialDevices(Uart8250? com1, int com1Irq, Uart8250? com2, int com2Irq,
    MicrosoftSerialMouse? mouse, bool mouseOnCom2)
{
    public bool CanCaptureState => (com1?.CanCaptureState ?? true) && (com2?.CanCaptureState ?? true)
        && (mouse?.CanCaptureState ?? true);

    public PcSerialBusState? CaptureState() => com1 is null && com2 is null && mouse is null ? null
        : new(com1?.CaptureState(), com1 is null ? null : com1Irq, com2?.CaptureState(), com2 is null ? null : com2Irq,
            mouse is not null && mouseOnCom2, mouse?.CaptureState());

    public void ValidateState(PcSerialBusState? state)
    {
        if (!CanCaptureState) throw new NotSupportedException("Serial ports have an external connection.");
        if (state is null)
        {
            if (com1 is not null || com2 is not null || mouse is not null)
                throw new InvalidDataException("Serial device configuration does not match.");
            return;
        }
        if ((com1 is null) != (state.Com1 is null) || (com2 is null) != (state.Com2 is null)
            || (mouse is null) != (state.Mouse is null) || state.Com1Irq != (com1 is null ? null : com1Irq)
            || state.Com2Irq != (com2 is null ? null : com2Irq) || state.MouseOnCom2 != (mouse is not null && mouseOnCom2))
            throw new InvalidDataException("Serial device configuration does not match.");
        if (state.Com1 is not null) com1!.ValidateState(state.Com1);
        if (state.Com2 is not null) com2!.ValidateState(state.Com2);
        if (state.Mouse is not null) mouse!.ValidateState(state.Mouse);
    }

    public void RestoreState(PcSerialBusState? state)
    {
        ValidateState(state);
        if (state?.Com1 is not null) com1!.RestoreState(state.Com1);
        if (state?.Com2 is not null) com2!.RestoreState(state.Com2);
        if (state?.Mouse is not null) mouse!.RestoreState(state.Mouse);
    }
}
