using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>Liczniki osi i przycisk lewej myszy Commodore 1351.</summary>
public sealed class C64Mouse1351
{
    private int _counterX = 63; // $FF przed pierwszym ruchem = licznik 63, więc pierwszy ruch jest ciągły z odczytem początkowym
    private int _counterY = 63;
    private bool _hasMoved;

    public bool LeftButton { get; private set; }
    public int CounterX => _counterX;
    public int CounterY => _counterY;

    public PaddleState State => new(
        _hasMoved ? (byte)(_counterX << 1) : (byte)0xFF,
        _hasMoved ? (byte)(_counterY << 1) : (byte)0xFF,
        LeftButton);

    /// <summary>Przesuwa pozycję o delty hosta; pozycje mają zakres 0–63.</summary>
    public PaddleState Move(int deltaX, int deltaY)
    {
        var nextX = (int)(((long)_counterX + deltaX) & 0x3F);
        var nextY = (int)(((long)_counterY + deltaY) & 0x3F);
        if (nextX != _counterX || nextY != _counterY) _hasMoved = true;
        _counterX = nextX;
        _counterY = nextY;
        return State;
    }

    public PaddleState SetLeftButton(bool pressed)
    {
        LeftButton = pressed;
        return State;
    }
}
