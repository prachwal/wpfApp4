using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Atom;

public sealed record AtomFdcState(byte Command, byte[] Parameters, byte[] Special, byte[] Buffer,
    int Position, int Expected, int Delay, byte Result, bool ResultFull, bool Interrupt, bool Request,
    bool Writing, int Drive, int Track, int Sector, int Size, int Count, bool Busy);

// Register and command descriptions: The Advanced Disk User Guide, chapter 3.
// Format and scan: Intel Peripheral Design Handbook (1979), pp. 1-120, 1-125, 1-129–1-131.
// Sector images provide decoded data. Flux, CRC errors and deleted marks are not represented.
public sealed class AtomFdc8271 : Fdc8271
{
    public new AtomFdcState CaptureState()
    {
        Fdc8271State s = base.CaptureState();
        return new(s.Command, s.Parameters, s.Special, s.Buffer, s.Position, s.Expected, s.Delay, s.Result,
            s.ResultFull, s.Interrupt, s.Request, s.Writing, s.Drive, s.Track, s.Sector, s.Size, s.Count, s.Busy);
    }

    public void RestoreState(AtomFdcState s) => base.RestoreState(new(s.Command, s.Parameters, s.Special,
        s.Buffer, s.Position, s.Expected, s.Delay, s.Result, s.ResultFull, s.Interrupt, s.Request,
        s.Writing, s.Drive, s.Track, s.Sector, s.Size, s.Count, s.Busy));
}
