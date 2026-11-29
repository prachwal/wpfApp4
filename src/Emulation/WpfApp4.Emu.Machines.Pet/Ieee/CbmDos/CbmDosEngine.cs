// Port z E:\emulators\cpu-vibe-001\src\Cpu.Pet\Devices (projekt uzytkownika): CbmDos/CbmDosEngine.cs.
using System.Text;
using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;

/// <summary>
/// CBM DOS na obrazie dyskietki. Każdy kanał (0-15) ma własny stan, więc kilka plików może być otwartych naraz.
/// Zapisywany plik trafia na obraz dopiero przy CLOSE; reset albo wysunięcie dyskietki porzuca go w całości.
/// </summary>
public sealed class CbmDosEngine
{
    private const int CommandChannel = 15;
    private const int LoadChannel = 0;
    private const int SaveChannel = 1;

    // Bajt więcej niż mieści dyskietka wystarcza, żeby zgłosić DISK FULL, a program nie zjada pamięci hosta.
    private const int MaxWriteBytes = 200_000;

    private sealed class Channel
    {
        public bool Writing;
        public bool Replace;
        public D64Image.FileType Type = D64Image.FileType.Prg;
        public byte[] Name = [];
        public List<byte> Data = [];
        public int Position;
    }

    private readonly Channel?[] _channels = new Channel?[16];
    private readonly List<byte> _command = [];
    private readonly List<byte> _name = [];
    private readonly List<byte> _errorOutput = [];
    private ICbmDosImage? _image;
    private int _errorPosition;
    private int _current = -1;
    private bool _naming;

    public bool DataAvailable => _current == CommandChannel
        ? _errorPosition < _errorOutput.Count
        : Current is { Writing: false } channel && channel.Position < channel.Data.Count;

    /// <summary>Ostatni zwrócony bajt zamykał kanał (linia EOI) - PET kończy LOAD-a na tym bajcie.</summary>
    public bool EoiPending { get; private set; }

    /// <summary>Dyskietka zapisywalna; dla read-only silnik zwraca 26 (WRITE PROTECT ON).</summary>
    public bool Writable { get; set; }

    /// <summary>Obraz dyskietki (podgląd katalogu i testy).</summary>
    public ICbmDosImage? Image => _image;

    /// <summary>Wołane po każdej zmianie obrazu (zapis pliku, scratch, rename, validate) - napęd utrwala wtedy plik .d64.</summary>
    public Action? Modified { get; set; }

    private Channel? Current => _current is >= 0 and < CommandChannel ? _channels[_current] : null;

    private void MarkModified() => Modified?.Invoke();

    /// <summary>Odpina obraz (wysunięcie dyskietki); silnik odpowiada wtedy "DRIVE NOT READY".</summary>
    public void DetachImage()
    {
        _image = null;
        ResetChannels();
        SetError("74,DRIVE NOT READY,00,00");
    }

    public void AttachImage(ICbmDosImage image)
    {
        _image = image;
        ResetChannels();
        SetError("73,CBM DOS V2.6 4040,00,00");
    }

    /// <summary>Zamyka wszystko bez zapisu.</summary>
    public void ResetChannels()
    {
        Array.Clear(_channels);
        _command.Clear();
        _name.Clear();
        _naming = false;
        _current = -1;
        EoiPending = false;
    }

    public void OpenName(byte channel)
    {
        _current = channel & 0x0F;
        _channels[_current] = null;
        _name.Clear();
        _naming = true;
    }

    public void SelectChannel(byte channel)
    {
        _current = channel & 0x0F;
        _naming = false;
        if (_current == CommandChannel && _errorPosition >= _errorOutput.Count) _errorPosition = 0;
    }

    public void ReceiveByte(byte data)
    {
        if (_naming)
        {
            if (_name.Count < 128) _name.Add(data);
        }
        else if (_current == CommandChannel)
        {
            if (_command.Count < 128) _command.Add(data);
        }
        else if (Current is { Writing: true } channel && channel.Data.Count < MaxWriteBytes)
        {
            channel.Data.Add(data);
        }
    }

    public void EndTransfer()
    {
        var opening = _naming;
        _naming = false;
        // Uszkodzony obraz ma dać błąd DOS, a nie wyjątek w wątku emulacji.
        Guard(() =>
        {
            if (opening)
            {
                if (_current == CommandChannel)
                {
                    _command.AddRange(_name);
                    RunCommand();
                }
                else
                {
                    Open(_current);
                }
            }
            else if (_current == CommandChannel && _command.Count > 0)
            {
                RunCommand();
            }
        });
    }

    public void CloseFile(byte channel)
    {
        var index = channel & 0x0F;
        if (index == CommandChannel)
        {
            _command.Clear();
            return;
        }

        var open = _channels[index];
        _channels[index] = null;
        if (open is { Writing: true }) Guard(() => Commit(open));
    }

    public bool TryGetByte(out byte data)
    {
        if (_current == CommandChannel)
        {
            if (_errorPosition < _errorOutput.Count)
            {
                data = _errorOutput[_errorPosition++];
                EoiPending = _errorPosition >= _errorOutput.Count;
                return true;
            }
        }
        else if (Current is { Writing: false } channel && channel.Position < channel.Data.Count)
        {
            data = channel.Data[channel.Position++];
            EoiPending = channel.Position >= channel.Data.Count;
            return true;
        }

        data = 0;
        return false;
    }

    private void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidDataException)
        {
            SetError("66,ILLEGAL TRACK OR SECTOR,00,00");
        }
    }

    private void RunCommand()
    {
        ProcessCommand();
        _command.Clear();
    }

    /// <summary>
    /// Nazwa ma postać <c>[@]d:nazwa[,SEQ|PRG|USR][,R|W|A]</c>. Kanał 0 to LOAD, kanał 1 to SAVE; na pozostałych
    /// domyślnie czyta się plik dowolnego typu. Wszystkie błędy widać w kanale 15 już po otwarciu.
    /// </summary>
    private void Open(int index)
    {
        if (_name.Count == 0)
        {
            SetError("30,SYNTAX ERROR,00,00");
            return;
        }

        if (_image is null)
        {
            SetError("74,DRIVE NOT READY,00,00");
            return;
        }

        // "$" (BASIC 1/2) i "$0" (DIRECTORY w BASIC 4) to katalog.
        if (_name[0] == (byte)'$' && index != SaveChannel)
        {
            _channels[index] = new Channel { Data = [.. _image.DirectoryListing()] };
            SetError("00, OK,00,00");
            return;
        }

        var parts = Encoding.Latin1.GetString([.. _name]).Split(',');
        D64Image.FileType? type = null;
        var mode = index == SaveChannel ? 'W' : 'R';
        foreach (var part in parts.Skip(1))
        {
            switch (part.Length == 0 ? ' ' : char.ToUpperInvariant(part[0]))
            {
                case 'S': type = D64Image.FileType.Seq; break;
                case 'P': type = D64Image.FileType.Prg; break;
                case 'U': type = D64Image.FileType.Usr; break;
                case 'R' when part.Length > 1 && char.ToUpperInvariant(part[1]) == 'E' && part.Length == 3 && char.ToUpperInvariant(part[2]) == 'L':
                case 'L':
                    SetError("64,FILE TYPE MISMATCH,00,00");
                    return;
                case 'R': mode = 'R'; break;
                case 'W': mode = 'W'; break;
                case 'A': mode = 'A'; break;
            }
        }

        var name = NormalizeFilenameBytes([.. _name.TakeWhile(static value => value != (byte)',')]);
        if (name.Length == 0)
        {
            SetError("30,SYNTAX ERROR,00,00");
            return;
        }

        // Katalog mieści 16 bajtów; dłuższą nazwę przycinamy przy zapisie i przy szukaniu.
        if (name.Length > 16) name = name[..16];

        var loading = index == LoadChannel;
        var entry = _image.DirectoryEntries().FirstOrDefault(
            file => (!loading || file.Type == D64Image.FileType.Prg) && (type is null || file.Type == type) && D64Image.Matches(name, file.Name));
        if (mode == 'R')
        {
            if (entry is null)
            {
                SetError("62,FILE NOT FOUND,00,00");
                return;
            }

            _channels[index] = new Channel { Data = [.. _image.ReadFile(entry)] };
            SetError("00, OK,00,00");
            return;
        }

        if (!TryGetWritable(out var image)) return;
        // Znaki, które CBM DOS czyta jako wzorzec albo składnię; resztę PETSCII zapisujemy bajt w bajt.
        if (name.Any(static value => value is (byte)'*' or (byte)'?' or (byte)':' or (byte)'=' or 0xA0))
        {
            SetError("33,SYNTAX ERROR,00,00");
            return;
        }

        var replace = _name[0] == (byte)'@';
        var existing = image.DirectoryEntries().FirstOrDefault(file => file.Name.AsSpan().SequenceEqual(name));
        if (mode == 'A')
        {
            if (existing is null)
            {
                SetError("62,FILE NOT FOUND,00,00");
                return;
            }

            _channels[index] = new Channel { Writing = true, Replace = true, Name = name, Type = existing.Type, Data = [.. image.ReadFile(existing)] };
        }
        else
        {
            if (existing is not null && !replace)
            {
                SetError("63,FILE EXISTS,00,00");
                return;
            }

            _channels[index] = new Channel
            {
                Writing = true, Replace = replace, Name = name,
                Type = type ?? (index == SaveChannel ? D64Image.FileType.Prg : D64Image.FileType.Seq),
            };
        }

        SetError("00, OK,00,00");
    }

    private void Commit(Channel file)
    {
        if (!TryGetWritable(out var image)) return;
        try
        {
            image.WriteFile(file.Name, file.Data.ToArray(), file.Type, file.Replace);
        }
        catch (IOException)
        {
            SetError("72,DISK FULL,00,00");
            return;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        {
            SetError("33,SYNTAX ERROR,00,00");
            return;
        }

        MarkModified();
        SetError("00, OK,00,00");
    }

    private void ProcessCommand()
    {
        string cmd = PetsciiToString(_command).Trim();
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

    /// <summary>Sama nazwa: bez przedrostka napędu ("0:", "@0:", "0.") i ścieżki "disk/".</summary>
    private static byte[] NormalizeFilenameBytes(List<byte> nameBytes)
    {
        var colon = nameBytes.IndexOf((byte)':');
        var start = colon + 1;
        var slash = nameBytes.FindLastIndex(static value => value == '/');
        if (slash >= start) start = slash + 1;
        if (start + 1 < nameBytes.Count && nameBytes[start] is >= (byte)'0' and <= (byte)'9' && nameBytes[start + 1] == '.')
            start += 2;
        return [.. nameBytes.Skip(start).Select(static value => value is >= (byte)'a' and <= (byte)'z' ? (byte)(value - 32) : value)];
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
}
