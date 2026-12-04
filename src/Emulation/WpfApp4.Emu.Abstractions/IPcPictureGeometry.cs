namespace WpfApp4.Emu.Abstractions;

/// <summary>
/// A PC video adapter whose picture size follows the mode (the MCGA: 640x400 or 640x480 lines). Adapters without it fill the fixed 640x400
/// frame of the session. Both values are pixels of the host picture; a 320-pixel mode is shown doubled horizontally and a 200-line mode doubled vertically.
/// </summary>
public interface IPcPictureGeometry
{
    int PictureWidth { get; }

    int PictureHeight { get; }
}
