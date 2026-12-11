namespace WpfApp4.Emu.Devices.Serial;

/// <summary>Device-side byte channel attached to the Commodore IEC bus.</summary>
public interface ICbmIecDevice
{
    int PrimaryAddress { get; }
    bool DataAvailable { get; }
    void OpenForHostWrite(byte secondaryAddress, bool openCommand);
    void OpenForHostRead(byte secondaryAddress, bool openCommand);
    void CloseChannel();
	void CloseSecondary(byte secondaryAddress);
    void Write(byte value);
    bool TryRead(out byte value);
}
