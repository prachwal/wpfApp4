using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Pet.Ieee;

/// <summary>Write-only IEEE-488 printer at primary address 4; OPEN names are not part of the print job.</summary>
/// <remarks>Per the PET 2001-8 User Manual (https://retro-bobbel.de/zimmers/cbm/manuals/pet/Pet_User_Manual_Model_2001-8.pdf) and CBM 4022 User Manual (https://www.manualslib.com/manual/3365821/Commodore-Cbm-Printer-4022.html): PET reserves 0-3, IEEE devices use 4-30, the 4022 defaults to address 4, and normal printing uses secondary address 0.</remarks>
public sealed class PetIeeePrinter(PrintCapture capture) : IIeeeDevice
{
    private bool _readingOpenName;
    private byte _secondaryAddress;

    public int PrimaryAddress => 4;
    public bool DataAvailable => false;
    public bool Eoi => false;

    public void OpenName(byte channel)
    {
        _secondaryAddress = channel;
        _readingOpenName = true;
    }

    public void SelectChannel(byte channel)
    {
        _secondaryAddress = channel;
        _readingOpenName = false;
    }

    public void EndTransfer() => _readingOpenName = false;

    public void CloseFile(byte channel) { }

    public void ResetChannels()
    {
        _readingOpenName = false;
        _secondaryAddress = 0;
    }

    public void Write(byte data)
    {
        if (!_readingOpenName && (_secondaryAddress is 0 or 7)) capture.Add(data);
    }

    public bool TryRead(out byte data)
    {
        data = 0;
        return false;
    }
}
