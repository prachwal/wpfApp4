// Port z E:\emulators\cpu-vibe-001\src\Cpu.Pet\Devices (projekt uzytkownika): CbmDos/CbmDosEngine.cs.
using System.Text;
using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;

public sealed class CbmDosEngine
{
    private ICbmDosImage? _image;
    private List<byte> _commandBuffer = [];
    private List<byte> _fileOutput = [];
    private int _filePosition;
    private List<byte> _errorOutput = [];
    private int _errorPosition;
    private byte _currentSecAddr = 0xFF;
    private bool _waitingForFilename;
    private bool _saveMode;
    private List<byte> _saveFilenameBytes = [];
    private bool _saveDataPhase;

    public bool DataAvailable =>
        _currentSecAddr == 15
            ? _errorPosition < _errorOutput.Count
            : _filePosition < _fileOutput.Count;

    /// <summary>Ostatni zwrócony bajt zamykał kanał (linia EOI) - PET kończy LOAD-a na tym bajcie.</summary>
    public bool EoiPending { get; private set; }

    /// <summary>Dyskietka zapisywalna; dla read-only silnik zwraca 26 (WRITE PROTECT ON).</summary>
    public bool Writable { get; set; }

    /// <summary>Obraz dyskietki (podgląd katalogu i testy).</summary>
    public ICbmDosImage? Image => _image;

    /// <summary>Wołane po każdej zmianie obrazu (zapis pliku, scratch, rename, validate) - napęd utrwala wtedy plik .d64.</summary>
    public Action? Modified { get; set; }

    private void MarkModified() => Modified?.Invoke();

    /// <summary>Odpina obraz (wysunięcie dyskietki); silnik odpowiada wtedy "DRIVE NOT READY".</summary>
    public void DetachImage()
    {
        _image = null;
        _fileOutput.Clear();
        _filePosition = 0;
        _errorOutput.Clear();
        _errorPosition = 0;
        SetError("74,DRIVE NOT READY,00,00");
    }

    public void AttachImage(ICbmDosImage image)
    {
        _image = image;
        SetError("73,CBM DOS V2.6 4040,00,00");
        _fileOutput.Clear();
        _filePosition = 0;
        _saveMode = false;
        _saveFilenameBytes.Clear();
        _saveDataPhase = false;
    }

    public void OpenChannel(byte secAddr)
    {
        _currentSecAddr = secAddr;
        _commandBuffer.Clear();

        switch (secAddr)
        {
            case 15:
                _waitingForFilename = false;
                _saveMode = false;
                _errorPosition = 0;
                break;

            case 0:
                _waitingForFilename = true;
                _saveMode = false;
                break;

            case 1:
                _waitingForFilename = !_saveDataPhase;
                _saveMode = true;
                break;

            default:
                // Channels 2-14: general file channels (BASIC 4 OPEN/GET#/INPUT#)
                if (secAddr <= 14)
                {
                    _waitingForFilename = true;
                    _saveMode = false;
                }
                else
                {
                    SetError("65,NO CHANNEL,00,00");
                }
                break;
        }
    }

    public void CloseChannel()
    {
        // Uszkodzony obraz ma dać błąd DOS, a nie wyjątek w wątku emulacji.
        try
        {
            CloseOpenChannel();
        }
        catch (InvalidDataException)
        {
            SetError("66,ILLEGAL TRACK OR SECTOR,00,00");
        }
    }

    private void CloseOpenChannel()
    {
        if (_saveMode && _saveDataPhase)
        {
            if (_commandBuffer.Count > 0)
                WriteSaveFile();
            _saveMode = false;
            _saveDataPhase = false;
            _waitingForFilename = false;
            return;
        }

        if (_saveMode && _waitingForFilename && _commandBuffer.Count > 0)
        {
            ProcessSaveFilename();
            _waitingForFilename = false;
            _saveDataPhase = true;
            return;
        }

        if (_saveMode && _waitingForFilename)
        {
            SetError("30,SYNTAX ERROR,00,00");
            _saveMode = false;
            _waitingForFilename = false;
            return;
        }

        if (_waitingForFilename && _commandBuffer.Count > 0)
        {
            ProcessFilename();
            _waitingForFilename = false;
            return;
        }

        if (_commandBuffer.Count > 0 && !_waitingForFilename && !_saveMode)
        {
            ProcessCommand();
            return;
        }

        _waitingForFilename = false;
    }

    public void ReceiveByte(byte data)
    {
        _commandBuffer.Add(data);
    }

    public bool TryGetByte(out byte data)
    {
        if (_currentSecAddr == 15)
        {
            if (_errorPosition < _errorOutput.Count)
            {
                data = _errorOutput[_errorPosition++];
                EoiPending = _errorPosition >= _errorOutput.Count;
                return true;
            }
        }
        else
        {
            if (_filePosition < _fileOutput.Count)
            {
                data = _fileOutput[_filePosition++];
                EoiPending = _filePosition >= _fileOutput.Count;
                return true;
            }
        }
        data = 0;
        return false;
    }

    private void ProcessCommand()
    {
        string cmd = PetsciiToString(_commandBuffer).Trim();
        if (string.IsNullOrEmpty(cmd))
        {
            SetError("00, OK,00,00");
            return;
        }

        if (_image is null)
        {
            SetError("74,DRIVE NOT READY,00,00");
            return;
        }

        char c = char.ToUpperInvariant(cmd[0]);
        switch (c)
        {
            case 'I': // INIT
                SetError("00, OK,00,00");
                return;

            case 'V': // VALIDATE
                if (!TryGetWritable(out var validated)) return;
                validated.Validate();
                MarkModified();
                SetError("00, OK,00,00");
                return;

            case 'S': // SCRATCH: "S0:NAZWA" albo "S:NAZWA"
                if (!TryGetWritable(out var scratched)) return;
                var scratchName = AfterColon(cmd);
                if (scratchName.Length == 0)
                {
                    SetError("30,SYNTAX ERROR,00,00");
                    return;
                }

                try
                {
                    scratched.DeleteFile(scratchName);
                }
                catch (FileNotFoundException)
                {
                    SetError("62,FILE NOT FOUND,00,00");
                    return;
                }

                MarkModified();
                SetError("00, OK,00,00");
                return;

            case 'R': // RENAME: "R:NOWA=STARA"
                if (!TryGetWritable(out var renamed)) return;
                var pair = AfterColon(cmd);
                var separator = pair.IndexOf('=');
                if (separator <= 0 || separator == pair.Length - 1)
                {
                    SetError("30,SYNTAX ERROR,00,00");
                    return;
                }

                try
                {
                    if (!renamed.RenameFile(AfterColon(pair[(separator + 1)..]), pair[..separator].Trim()))
                    {
                        SetError("62,FILE NOT FOUND,00,00");
                        return;
                    }
                }
                catch (IOException)
                {
                    SetError("63,FILE EXISTS,00,00");
                    return;
                }

                MarkModified();
                SetError("00, OK,00,00");
                return;

            default:
                SetError("30,SYNTAX ERROR,00,00");
                return;
        }
    }

    /// <summary>Tekst po dwukropku (np. <c>S0:NAZWA</c> → <c>NAZWA</c>) albo cały tekst, gdy dwukropka nie ma.</summary>
    private static string AfterColon(string command)
    {
        var colon = command.IndexOf(':');
        return (colon >= 0 ? command[(colon + 1)..] : command).Trim();
    }

    private bool TryGetWritable(out D64Image image)
    {
        image = (_image as D64DosImage)?.Image!;
        if (Writable && image is not null) return true;
        SetError("26,WRITE PROTECT ON,00,00");
        return false;
    }

    private void ProcessFilename()
    {
        // Poprzedni, niedoczytany plik nie może udawać zawartości nowego.
        _fileOutput.Clear();
        _filePosition = 0;
        if (_image is null)
        {
            SetError("74,DRIVE NOT READY,00,00");
            return;
        }

        // "$" (BASIC 1/2) i "$0" (DIRECTORY w BASIC 4) to katalog.
        if (_commandBuffer[0] == (byte)'$')
        {
            _fileOutput.AddRange(_image.DirectoryListing());
            SetError("00, OK,00,00");
            return;
        }

        var name = NormalizeFilenameBytes(_commandBuffer);
        // LOAD (kanał 0) czyta tylko PRG; kanały danych otwierają też SEQ i USR.
        var entry = name.Length == 0 ? null : _image.DirectoryEntries().FirstOrDefault(
            file => (_currentSecAddr != 0 || file.Type == D64Image.FileType.Prg) && D64Image.Matches(name, file.Name));
        if (entry is null)
        {
            SetError("62,FILE NOT FOUND,00,00");
            return;
        }

        _fileOutput.AddRange(_image.ReadFile(entry));
        SetError("00, OK,00,00");
    }

    /// <summary>Sama nazwa: bez przedrostka napędu ("0:", "@0:", "0.") i przyrostków ",P,W".</summary>
    private static byte[] NormalizeFilenameBytes(List<byte> nameBytes)
    {
        var colon = nameBytes.IndexOf((byte)':');
        var start = colon + 1;
        var slash = nameBytes.FindLastIndex(static value => value == '/');
        if (slash >= start) start = slash + 1;
        if (start + 1 < nameBytes.Count && nameBytes[start] is >= (byte)'0' and <= (byte)'9' && nameBytes[start + 1] == '.')
            start += 2;
        var comma = nameBytes.FindIndex(start, static value => value == ',');
        var length = (comma < 0 ? nameBytes.Count : comma) - start;
        return [.. nameBytes.GetRange(start, length).Select(static value => value is >= (byte)'a' and <= (byte)'z' ? (byte)(value - 32) : value)];
    }

    private void ProcessSaveFilename()
    {
        _saveFilenameBytes = new List<byte>(_commandBuffer);
        SetError("00, OK,00,00");
    }

    private void WriteSaveFile()
    {
        if (_image is null)
        {
            SetError("74,DRIVE NOT READY,00,00");
            return;
        }

        if (!TryGetWritable(out var image)) return;
        var name = NormalizeFilenameBytes(_saveFilenameBytes);
        if (name.Length == 0 || _commandBuffer.Count < 2)
        {
            SetError("30,SYNTAX ERROR,00,00");
            return;
        }

        var replace = _saveFilenameBytes[0] == (byte)'@';
        if (!replace && image.DirectoryEntries().Any(file => D64Image.Matches(name, file.Name)))
        {
            SetError("63,FILE EXISTS,00,00");
            return;
        }

        try
        {
            image.WriteFile(Encoding.ASCII.GetString(name), _commandBuffer.ToArray(), D64Image.FileType.Prg, replace);
        }
        catch (IOException)
        {
            SetError("72,DISK FULL,00,00");
            return;
        }
        catch (ArgumentException)
        {
            SetError("33,SYNTAX ERROR,00,00");
            return;
        }

        _fileOutput.Clear();
        _filePosition = 0;
        MarkModified();
        SetError("00, OK,00,00");
    }

    private void SetError(string message)
    {
        _errorOutput.Clear();
        _errorPosition = 0;
        foreach (char ch in message)
            _errorOutput.Add((byte)ch);
        _errorOutput.Add(0x0D);
        _errorPosition = 0;
    }

    private static string PetsciiToString(List<byte> bytes)
    {
        var chars = new char[bytes.Count];
        for (int i = 0; i < bytes.Count; i++)
        {
            byte b = bytes[i];
            if (b >= 0x20 && b < 0x7F)
                chars[i] = (char)b;
            else if (b == 0x0D || b == 0x0A)
                chars[i] = ' ';
            else
                chars[i] = (char)b;
        }
        return new string(chars).TrimEnd('\0', ' ');
    }

    public void Reset()
    {
        _commandBuffer.Clear();
        _fileOutput.Clear();
        _filePosition = 0;
        _errorOutput.Clear();
        _errorPosition = 0;
        _currentSecAddr = 0xFF;
        _waitingForFilename = false;
        SetError("73,CBM DOS V2.6 4040,00,00");
    }
}
