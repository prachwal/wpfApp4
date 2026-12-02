using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Cpm;

/// <summary>The part of the BDOS state kept in a save state. An unfinished directory search is not kept.</summary>
public sealed record CpmBdosState(
    int CurrentDisk, int CurrentUser, int ConsoleColumn, bool DiskWriteProtected, ushort DmaAddress,
    byte? PendingInput, bool IgnoreLineFeed, ushort? PendingLineAddress, int PendingLineCount, bool PrinterEcho = false);

/// <summary>
/// CP/M 2.2 BDOS calls implemented on the host: console I/O and one drive that is a folder on disk, with user areas
/// 1-15 as USER01..USER15 subfolders. Calls that are not implemented (random access and file size, 33-37 and 40, among others)
/// end the program with a message instead of failing silently.
/// </summary>
public sealed class CpmBdos
{
    private const ushort DiskParameterBlockAddress = 0xF100;
    private const ushort AllocationVectorAddress = 0xF200;
    private const ushort DirectoryMax = 63;
    private const ushort DiskSizeMax = 242;
    private const int AllocationBlockSize = 1024;
    private static readonly byte[] DiskParameterBlock = [26, 0, 3, 7, 0, 242, 0, 63, 0, 0xC0, 0, 16, 0, 2, 0];
    private readonly Action<byte> _consoleOut;
    private readonly Action<byte>? _listOut;
    private readonly Func<byte?> _consoleIn;
    private string? _diskADirectory;
    private byte? _pendingInput;
    private bool _ignoreLineFeedAfterCarriageReturn;
    private ushort? _pendingLineAddress;
    private int _pendingLineCount;
    private int _consoleColumn;
    private int _currentDisk;
    private int _currentUser;
    private bool _diskWriteProtected;
    private bool _printerEcho;
    private ushort _dmaAddress = 0x0080;
    private string[] _searchMatches = [];
    private int _searchIndex;

    private enum LineReadResult { Waiting, Completed, WarmBoot }

    public CpmBdos(Action<byte> consoleOut, Func<byte?> consoleIn, string? diskADirectory = null, Action<byte>? listOut = null)
    {
        ArgumentNullException.ThrowIfNull(consoleOut);
        ArgumentNullException.ThrowIfNull(consoleIn);
        _consoleOut = consoleOut;
        _consoleIn = consoleIn;
        _listOut = listOut;
        _diskADirectory = string.IsNullOrWhiteSpace(diskADirectory) ? null : Path.GetFullPath(diskADirectory);
    }

    public bool WarmBooted { get; private set; }

    /// <summary>Number of the last call that is not implemented, or null.</summary>
    public int? LastUnsupportedFunction { get; private set; }

    /// <summary>Folder shown to programs as drive A:. It is created on the first write.</summary>
    public string? DriveDirectory
    {
        get => _diskADirectory;
        set
        {
            _diskADirectory = string.IsNullOrWhiteSpace(value) ? null : Path.GetFullPath(value);
            _searchMatches = [];
            _searchIndex = 0;
        }
    }

    /// <summary>Protection chosen by the user; unlike BDOS function 28 it survives a warm boot.</summary>
    public bool HostWriteProtected { get; set; }

    public int CurrentUser => _currentUser;

    private bool IsWriteProtected => HostWriteProtected || _diskWriteProtected;

    public void Install(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        machine.Traps.Add(0x0005, Handle);
        machine.Traps.Add(0x0000, HandleWarmBoot);
    }

    public void Reset()
    {
        ResetInputState();
        _consoleColumn = 0;
        _currentDisk = 0;
        _currentUser = 0;
        _diskWriteProtected = false;
        _printerEcho = false;
        _dmaAddress = 0x0080;
        _searchMatches = [];
        _searchIndex = 0;
    }

    internal void ResetForWarmBoot()
    {
        ResetInputState();
        _diskWriteProtected = false;
    }

    internal void WriteConsoleCharacter(byte value) => WriteConsole(value);

    private void ResetInputState()
    {
        WarmBooted = false;
        _pendingInput = null;
        _ignoreLineFeedAfterCarriageReturn = false;
        _pendingLineAddress = null;
        _pendingLineCount = 0;
    }

    public TrapResult Handle(IDebuggableCpu cpu, IBus bus)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(bus);
        try
        {
            return HandleCall(cpu, bus);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            cpu.SetRegister("A", 0xFF);
            ReturnToCaller(cpu, bus);
            return new TrapResult(17);
        }
    }

    private TrapResult HandleCall(IDebuggableCpu cpu, IBus bus)
    {

        var function = (byte)cpu.GetRegister("C");
        switch (function)
        {
            case 0:
                cpu.SetRegister("PC", 0);
                return new TrapResult(17);
            case 1:
                if (ReadInput() is not { } character) return new TrapResult(17);
                if (character == 0x03)
                {
                    cpu.SetRegister("PC", 0);
                    return new TrapResult(17);
                }
                cpu.SetRegister("A", character);
                if ((character >= 0x20 && character != 0x7F) || character is 0x09 or 0x0A or 0x0D or 0x08)
                    WriteConsole(character);
                break;
            case 2:
                WriteConsole((byte)cpu.GetRegister("E"));
                break;
            case 3:
                cpu.SetRegister("A", 0x1A); // no paper tape reader: end of input
                break;
            case 4:
                break; // punch output is not connected
            case 5:
                _listOut?.Invoke((byte)cpu.GetRegister("E"));
                break;
            case 6:
                var directValue = (byte)cpu.GetRegister("E");
                if (directValue == 0xFF) cpu.SetRegister("A", ReadDirectInput() ?? 0);
                else
                {
                    _consoleOut(directValue);
                    TrackConsoleColumn(directValue);
                }
                break;
            case 7:
                cpu.SetRegister("A", bus.Read(3));
                break;
            case 8:
                bus.Write(3, (byte)cpu.GetRegister("E"));
                break;
            case 9:
                WriteString(cpu, bus);
                break;
            case 10:
                var lineResult = ReadLine(cpu, bus);
                if (lineResult == LineReadResult.Waiting) return new TrapResult(17);
                if (lineResult == LineReadResult.WarmBoot)
                {
                    _pendingLineAddress = null;
                    _pendingLineCount = 0;
                    cpu.SetRegister("PC", 0);
                    return new TrapResult(17);
                }
                break;
            case 11:
                cpu.SetRegister("A", HasInput() ? 0xFF : 0);
                break;
            case 12:
                cpu.SetRegister("H", 0x00);
                cpu.SetRegister("L", 0x22);
                cpu.SetRegister("A", 0x22);
                cpu.SetRegister("B", 0x00);
                break;
            case 13:
                _currentDisk = 0;
                _diskWriteProtected = false;
                _dmaAddress = 0x0080;
                break;
            case 14:
                _currentDisk = (byte)cpu.GetRegister("E");
                cpu.SetRegister("A", _currentDisk == 0 ? 0 : 0xFF);
                if (_currentDisk != 0) _currentDisk = 0;
                break;
            case 15:
                SetStatus(cpu, OpenFile(bus, GetFcbAddress(cpu)));
                break;
            case 16:
                SetStatus(cpu, CloseFile(bus, GetFcbAddress(cpu)));
                break;
            case 17:
                SetStatus(cpu, SearchFirst(bus, GetFcbAddress(cpu)));
                break;
            case 18:
                SetStatus(cpu, SearchNext(bus));
                break;
            case 19:
                SetStatus(cpu, DeleteFiles(bus, GetFcbAddress(cpu)));
                break;
            case 20:
                SetStatus(cpu, ReadSequential(bus, GetFcbAddress(cpu)));
                break;
            case 21:
                SetStatus(cpu, WriteSequential(bus, GetFcbAddress(cpu)));
                break;
            case 22:
                SetStatus(cpu, MakeFile(bus, GetFcbAddress(cpu)));
                break;
            case 23:
                SetStatus(cpu, RenameFile(bus, GetFcbAddress(cpu)));
                break;
            case 24:
                SetHl(cpu, 1); // only A: is logged in
                break;
            case 25:
                cpu.SetRegister("A", _currentDisk);
                break;
            case 26:
                _dmaAddress = (ushort)((cpu.GetRegister("D") << 8) | cpu.GetRegister("E"));
                break;
            case 27:
                WriteAllocationVector(bus);
                SetHl(cpu, AllocationVectorAddress);
                break;
            case 28:
                _diskWriteProtected = true;
                break;
            case 29:
                cpu.SetRegister("H", 0);
                cpu.SetRegister("L", _diskWriteProtected ? 1 : 0);
                break;
            case 30:
                SetStatus(cpu, SetFileAttributes(bus, GetFcbAddress(cpu)));
                break;
            case 31:
                for (var index = 0; index < DiskParameterBlock.Length; index++)
                    bus.Write((ushort)(DiskParameterBlockAddress + index), DiskParameterBlock[index]);
                SetHl(cpu, DiskParameterBlockAddress);
                break;
            case 32:
                var user = (byte)cpu.GetRegister("E");
                if (user == 0xFF) cpu.SetRegister("A", _currentUser);
                else if (user <= 15) _currentUser = user;
                else cpu.SetRegister("A", 0xFF);
                break;
            default:
                // A program that relies on a missing call cannot continue correctly, so it is ended.
                LastUnsupportedFunction = function;
                WriteLine($"\r\nBDOS function {function} is not supported");
                cpu.SetRegister("PC", 0);
                return new TrapResult(17);
        }

        ReturnToCaller(cpu, bus);
        return new TrapResult(17);
    }

    internal void WriteLine(string text)
    {
        foreach (char c in text)
        {
            WriteConsole((byte)c);
        }

        WriteConsole(0x0D);
        WriteConsole(0x0A);
    }

    internal int ConsoleColumn => _consoleColumn;

    /// <summary>Next typed key for the command processor, with CR LF folded to CR.</summary>
    internal byte? ReadKey() => ReadInput();

    public CpmBdosState CaptureState() => new(
        _currentDisk, _currentUser, _consoleColumn, _diskWriteProtected, _dmaAddress,
        _pendingInput, _ignoreLineFeedAfterCarriageReturn, _pendingLineAddress, _pendingLineCount, _printerEcho);

    /// <exception cref="InvalidDataException">The values cannot come from this BDOS.</exception>
    public void RestoreState(CpmBdosState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.CurrentDisk != 0 || state.CurrentUser is < 0 or > 15 || state.ConsoleColumn < 0 || state.PendingLineCount is < 0 or > 255)
        {
            throw new InvalidDataException("Not a BDOS state.");
        }

        ResetInputState();
        _currentDisk = state.CurrentDisk;
        _currentUser = state.CurrentUser;
        _consoleColumn = state.ConsoleColumn;
        _diskWriteProtected = state.DiskWriteProtected;
        _printerEcho = state.PrinterEcho;
        _dmaAddress = state.DmaAddress;
        _pendingInput = state.PendingInput;
        _ignoreLineFeedAfterCarriageReturn = state.IgnoreLineFeed;
        _pendingLineAddress = state.PendingLineAddress;
        _pendingLineCount = state.PendingLineCount;
        _searchMatches = [];
        _searchIndex = 0;
    }

    internal bool TrySelectUser(int user)
    {
        if (user is < 0 or > 15)
        {
            return false;
        }

        _currentUser = user;
        return true;
    }

    /// <summary>Files of the current user area that have a valid CP/M name and match the 8+3 pattern.</summary>
    internal IReadOnlyList<string> FindFiles(string namePattern, string extensionPattern)
    {
        if (_diskADirectory is null)
        {
            return [];
        }

        string directory = GetUserDirectory(create: false);
        return !Directory.Exists(directory)
            ? []
            : [.. Directory.EnumerateFiles(directory)
                .Where(path => IsCpmFileName(Path.GetFileName(path)) && MatchesFcb(Path.GetFileName(path), namePattern, extensionPattern))
                .Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Host path of a CP/M file name in the current user area, or null when the name is not acceptable.</summary>
    internal string? ResolveFileName(string fileName) =>
        _diskADirectory is not null && IsCpmFileName(fileName) ? Path.Combine(GetUserDirectory(create: false), fileName.ToUpperInvariant()) : null;

    internal static bool IsCpmFileName(string fileName)
    {
        string[] parts = fileName.Split('.');
        return parts.Length <= 2
            && parts[0].Length is >= 1 and <= 8
            && (parts.Length == 1 || parts[1].Length <= 3)
            && parts.All(part => IsSafeFcbText(part))
            && !IsReservedDeviceName(parts[0]);
    }

    // Opening these on Windows reaches a device instead of a file.
    private static bool IsReservedDeviceName(string name) =>
        name.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL"
        || (name.Length == 4 && char.IsAsciiDigit(name[3]) && (name[..3].ToUpperInvariant() is "COM" or "LPT"));

    private TrapResult HandleWarmBoot(IDebuggableCpu cpu, IBus bus)
    {
        WarmBooted = true;
        return new TrapResult(1, true);
    }

    private void WriteString(IDebuggableCpu cpu, IBus bus)
    {
        var address = (ushort)((cpu.GetRegister("D") << 8) | (byte)cpu.GetRegister("E"));
        for (var count = 0; count < 0x10000; count++)
        {
            var value = bus.Read(address);
            if (value == '$')
            {
                return;
            }

            WriteConsole(value);
            address++;
        }
    }

    private static ushort GetFcbAddress(IDebuggableCpu cpu) => (ushort)((cpu.GetRegister("D") << 8) | cpu.GetRegister("E"));

    private static void SetStatus(IDebuggableCpu cpu, byte status) => cpu.SetRegister("A", status);

    private static void SetHl(IDebuggableCpu cpu, ushort value)
    {
        cpu.SetRegister("H", value >> 8);
        cpu.SetRegister("L", value & 0xFF);
    }

    private void WriteAllocationVector(IBus bus)
    {
        var vector = new byte[(DiskSizeMax + 8) / 8];
        vector[0] = 0xC0; // CP/M directory occupies allocation blocks 0 and 1.
        if (_diskADirectory is not null && Directory.Exists(_diskADirectory))
        {
            var nextBlock = 2;
            foreach (var path in EnumerateDiskFiles().OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                var blockCount = (new FileInfo(path).Length + AllocationBlockSize - 1) / AllocationBlockSize;
                for (var block = 0; block < blockCount && nextBlock <= DiskSizeMax; block++, nextBlock++)
                    vector[nextBlock >> 3] |= (byte)(1 << (nextBlock & 7));
            }
        }
        for (var index = 0; index < vector.Length; index++)
            bus.Write((ushort)(AllocationVectorAddress + index), vector[index]);
    }

    private IEnumerable<string> EnumerateDiskFiles()
    {
        if (_diskADirectory is null || !Directory.Exists(_diskADirectory)) yield break;
        foreach (var path in Directory.EnumerateFiles(_diskADirectory)) yield return path;
        foreach (var directory in Directory.EnumerateDirectories(_diskADirectory, "USER??"))
        {
            var suffix = Path.GetFileName(directory).AsSpan(4);
            if (!int.TryParse(suffix, out var user) || user is < 1 or > 15) continue;
            foreach (var path in Directory.EnumerateFiles(directory)) yield return path;
        }
    }

    private byte OpenFile(IBus bus, ushort address)
    {
        var path = ResolveFcbPath(bus, address);
        if (path is null || !File.Exists(path)) return 0xFF;
        bus.Write((ushort)(address + 12), 0);
        bus.Write((ushort)(address + 32), 0);
        SetExtentRecordCount(bus, address, path, 0);
        return 0;
    }

    private byte CloseFile(IBus bus, ushort address) => ResolveFcbPath(bus, address) is { } path && File.Exists(path) ? (byte)0 : (byte)0xFF;

    private byte MakeFile(IBus bus, ushort address)
    {
        if (IsWriteProtected) return 0xFF;
        var path = ResolveFcbPath(bus, address);
        if (path is null) return 0xFF;
        try
        {
            if (!File.Exists(path) && Directory.Exists(_diskADirectory) && EnumerateDiskFiles().Count() >= DirectoryMax + 1) return 0xFF;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (File.Create(path)) { }
            bus.Write((ushort)(address + 12), 0);
            bus.Write((ushort)(address + 15), 0);
            bus.Write((ushort)(address + 32), 0);
            return 0;
        }
        catch (IOException) { return 0xFF; }
        catch (UnauthorizedAccessException) { return 0xFF; }
    }

    private byte ReadSequential(IBus bus, ushort address)
    {
        var path = ResolveFcbPath(bus, address);
        if (path is null || !File.Exists(path)) return 0xFF;
        var position = GetRecordPosition(bus, address);
        var bytes = new byte[128];
        Array.Fill(bytes, (byte)0x1A);
        try
        {
            using var stream = File.OpenRead(path);
            if (position >= stream.Length) return 1;
            stream.Position = position;
            var count = stream.Read(bytes, 0, bytes.Length);
            if (count == 0) return 1;
        }
        catch (IOException) { return 0xFF; }
        catch (UnauthorizedAccessException) { return 0xFF; }
        for (var index = 0; index < bytes.Length; index++) bus.Write((ushort)(_dmaAddress + index), bytes[index]);
        AdvanceFcbRecord(bus, address);
        return 0;
    }

    private byte WriteSequential(IBus bus, ushort address)
    {
        if (IsWriteProtected) return 0xFF;
        var path = ResolveFcbPath(bus, address);
        if (path is null) return 0xFF;
        var position = GetRecordPosition(bus, address);
        try
        {
            var fileLength = File.Exists(path) ? new FileInfo(path).Length : 0;
            var otherBlocks = EnumerateDiskFiles().Where(existingPath => !string.Equals(existingPath, path, StringComparison.OrdinalIgnoreCase))
                .Sum(existingPath => (new FileInfo(existingPath).Length + AllocationBlockSize - 1) / AllocationBlockSize);
            var requiredBlocks = (Math.Max(fileLength, position + 128) + AllocationBlockSize - 1) / AllocationBlockSize;
            if (otherBlocks + requiredBlocks > DiskSizeMax + 1 - 2) return 0xFF;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
            stream.Position = position;
            for (var index = 0; index < 128; index++) stream.WriteByte(bus.Read((ushort)(_dmaAddress + index)));
            AdvanceFcbRecord(bus, address);
            SetExtentRecordCount(bus, address, path, (byte)(bus.Read((ushort)(address + 15)) + 1));
            return 0;
        }
        catch (IOException) { return 0xFF; }
        catch (UnauthorizedAccessException) { return 0xFF; }
    }

    // The control block holds the old name and, 16 bytes further, the new one. Nothing is overwritten.
    private byte RenameFile(IBus bus, ushort address)
    {
        if (IsWriteProtected
            || ResolveFcbPath(bus, address) is not { } oldPath
            || ResolveFcbPath(bus, (ushort)(address + 16)) is not { } newPath
            || !File.Exists(oldPath)
            || File.Exists(newPath))
        {
            return 0xFF;
        }

        File.Move(oldPath, newPath);
        return 0;
    }

    private byte SearchFirst(IBus bus, ushort address)
    {
        _searchMatches = [];
        _searchIndex = 0;
        if (_diskADirectory is null || !IsFcbDriveSupported(bus, address)) return 0xFF;
        var directory = GetUserDirectory(create: false);
        if (!Directory.Exists(directory)) return 0xFF;
        var name = ReadFcbName(bus, address, 1, 8);
        var extension = ReadFcbName(bus, address, 9, 3);
        _searchMatches = Directory.EnumerateFiles(directory)
            .Where(path => IsCpmFileName(Path.GetFileName(path)) && MatchesFcb(Path.GetFileName(path), name, extension))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return WriteSearchResult(bus);
    }

    private byte SearchNext(IBus bus) => WriteSearchResult(bus);

    private byte WriteSearchResult(IBus bus)
    {
        if (_searchIndex >= _searchMatches.Length) return 0xFF;
        for (var slot = 0; slot < 4; slot++)
        {
            var entry = (ushort)(_dmaAddress + slot * 32);
            for (var offset = 0; offset < 32; offset++) bus.Write((ushort)(entry + offset), 0xE5);
            var matchIndex = _searchIndex + slot;
            if (matchIndex >= _searchMatches.Length) continue;
            var fileName = Path.GetFileName(_searchMatches[matchIndex]);
            bus.Write(entry, (byte)_currentUser);
            WriteNameToDirectoryEntry(bus, entry, fileName);
            var records = (int)Math.Min(128, (new FileInfo(_searchMatches[matchIndex]).Length + 127) / 128);
            bus.Write((ushort)(entry + 15), (byte)records);
        }
        var result = (byte)(_searchIndex & 3);
        _searchIndex += 4;
        return result;
    }

    private byte DeleteFiles(IBus bus, ushort address)
    {
        if (IsWriteProtected) return 0xFF;
        if (_diskADirectory is null || !IsFcbDriveSupported(bus, address)) return 0xFF;
        var directory = GetUserDirectory(create: false);
        if (!Directory.Exists(directory)) return 0xFF;
        var name = ReadFcbName(bus, address, 1, 8);
        var extension = ReadFcbName(bus, address, 9, 3);
        var deleted = false;
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            if (!IsCpmFileName(Path.GetFileName(path)) || !MatchesFcb(Path.GetFileName(path), name, extension)) continue;
            try { File.Delete(path); deleted = true; }
            catch (IOException) { return 0xFF; }
            catch (UnauthorizedAccessException) { return 0xFF; }
        }
        return deleted ? (byte)0 : (byte)0xFF;
    }

    private byte SetFileAttributes(IBus bus, ushort address)
    {
        if (IsWriteProtected) return 0xFF;
        var path = ResolveFcbPath(bus, address);
        if (path is null || !File.Exists(path)) return 0xFF;
        try
        {
            var attributes = File.GetAttributes(path);
            attributes = SetAttribute(attributes, FileAttributes.ReadOnly, (bus.Read((ushort)(address + 9)) & 0x80) != 0);
            attributes = SetAttribute(attributes, FileAttributes.System, (bus.Read((ushort)(address + 10)) & 0x80) != 0);
            attributes = SetAttribute(attributes, FileAttributes.Archive, (bus.Read((ushort)(address + 11)) & 0x80) != 0);
            File.SetAttributes(path, attributes);
            return 0;
        }
        catch (IOException) { return 0xFF; }
        catch (UnauthorizedAccessException) { return 0xFF; }
    }

    private static FileAttributes SetAttribute(FileAttributes attributes, FileAttributes flag, bool enabled) =>
        enabled ? attributes | flag : attributes & ~flag;

    private string? ResolveFcbPath(IBus bus, ushort address)
    {
        if (_diskADirectory is null || !IsFcbDriveSupported(bus, address)) return null;
        var name = ReadFcbName(bus, address, 1, 8).TrimEnd();
        var extension = ReadFcbName(bus, address, 9, 3).TrimEnd();
        if (name.Length == 0 || name.IndexOfAny(['*', '?']) >= 0 || extension.IndexOfAny(['*', '?']) >= 0) return null;
        if (!IsSafeFcbText(name) || !IsSafeFcbText(extension) || IsReservedDeviceName(name)) return null;
        var fileName = extension.Length == 0 ? name : $"{name}.{extension}";
        var directory = GetUserDirectory(create: false);
        return Path.Combine(directory, fileName);
    }

    private static bool IsFcbDriveSupported(IBus bus, ushort address) => bus.Read(address) <= 1;

    private string GetUserDirectory(bool create)
    {
        var root = _diskADirectory!;
        var directory = _currentUser == 0 ? root : Path.Combine(root, $"USER{_currentUser:D2}");
        if (create) Directory.CreateDirectory(directory);
        return directory;
    }

    private static string ReadFcbName(IBus bus, ushort address, int offset, int length)
    {
        Span<char> chars = stackalloc char[length];
        for (var index = 0; index < length; index++)
        {
            var value = (byte)(bus.Read((ushort)(address + offset + index)) & 0x7F);
            chars[index] = value is >= 0x20 and <= 0x7E ? char.ToUpperInvariant((char)value) : ' ';
        }
        return new string(chars);
    }

    private static bool IsSafeFcbText(string value) => value.All(character => char.IsAsciiLetterOrDigit(character) || "!#$%&'()_-@^{}~".Contains(character));

    private static bool MatchesFcb(string fileName, string namePattern, string extensionPattern)
    {
        var parts = fileName.Split('.', 2);
        return MatchesField(parts[0], namePattern) && MatchesField(parts.Length > 1 ? parts[1] : string.Empty, extensionPattern);
    }

    private static bool MatchesField(string value, string pattern)
    {
        value = value.ToUpperInvariant();
        pattern = pattern.TrimEnd();
        if (pattern.Contains('*')) pattern = pattern.Replace('*', '?').PadRight(8, '?');
        if (pattern.Length < 3 && value.Length > pattern.Length) return false;
        if (pattern.Length > 3 && pattern.Length < 8) pattern = pattern.PadRight(8, ' ');
        var length = Math.Max(value.Length, pattern.Length);
        for (var index = 0; index < length; index++)
        {
            var expected = index < pattern.Length ? pattern[index] : ' ';
            var actual = index < value.Length ? value[index] : ' ';
            if (expected != '?' && expected != actual) return false;
        }
        return true;
    }

    private static void WriteNameToDirectoryEntry(IBus bus, ushort entry, string fileName)
    {
        var parts = fileName.Split('.', 2);
        var name = parts[0].PadRight(8)[..8];
        var extension = (parts.Length > 1 ? parts[1] : string.Empty).PadRight(3)[..3];
        for (var index = 0; index < 8; index++) bus.Write((ushort)(entry + 1 + index), (byte)name[index]);
        for (var index = 0; index < 3; index++) bus.Write((ushort)(entry + 9 + index), (byte)extension[index]);
    }

    private static long GetRecordPosition(IBus bus, ushort address) => ((long)(bus.Read((ushort)(address + 12)) & 0x1F) * 128 + bus.Read((ushort)(address + 32))) * 128;

    private static void AdvanceFcbRecord(IBus bus, ushort address)
    {
        var record = (byte)(bus.Read((ushort)(address + 32)) + 1);
        if (record == 128)
        {
            record = 0;
            bus.Write((ushort)(address + 12), (byte)((bus.Read((ushort)(address + 12)) + 1) & 0x1F));
            bus.Write((ushort)(address + 15), 0);
        }
        bus.Write((ushort)(address + 32), record);
    }

    private static void SetExtentRecordCount(IBus bus, ushort address, string path, byte currentCount)
    {
        var extent = bus.Read((ushort)(address + 12)) & 0x1F;
        var fileLength = File.Exists(path) ? new FileInfo(path).Length : 0;
        var totalRecords = (fileLength + 127) / 128;
        var priorRecords = extent * 128L;
        var remainingRecords = Math.Clamp(totalRecords - priorRecords, 0, 128);
        bus.Write((ushort)(address + 15), (byte)Math.Max(currentCount, remainingRecords));
    }

    private LineReadResult ReadLine(IDebuggableCpu cpu, IBus bus)
    {
        var address = (ushort)((cpu.GetRegister("D") << 8) | (byte)cpu.GetRegister("E"));
        var maxLength = bus.Read(address);
        if (maxLength == 0)
        {
            _pendingLineAddress = null;
            _pendingLineCount = 0;
            bus.Write((ushort)(address + 1), 0);
            return LineReadResult.Completed;
        }
        if (_pendingLineAddress != address)
        {
            _pendingLineAddress = address;
            _pendingLineCount = 0;
        }
        var count = _pendingLineCount;
        while (count < maxLength)
        {
            var input = ReadInput();
            if (input is null)
            {
                _pendingLineCount = count;
                bus.Write((ushort)(address + 1), (byte)count);
                return LineReadResult.Waiting;
            }

            if (input is 0x0D or 0x0A)
            {
                WriteConsole(0x0D);
                WriteConsole(0x0A);
                break;
            }

            if (input == 0x03 && count == 0) return LineReadResult.WarmBoot;

            if (input is 0x08 or 0x7F)
            {
                if (count > 0)
                {
                    count--;
                    EchoEraseCharacter();
                }
                continue;
            }

            if (input == 0x15)
            {
                WriteConsole(0x0D);
                WriteConsole(0x0A);
                count = 0;
                continue;
            }

            if (input == 0x18)
            {
                while (count > 0)
                {
                    count--;
                    EchoEraseCharacter();
                }
                continue;
            }

            if (input == 0x12)
            {
                WriteConsole(0x0D);
                WriteConsole(0x0A);
                for (var index = 0; index < count; index++)
                    WriteConsole(bus.Read((ushort)(address + index + 2)));
                continue;
            }

            if (input == 0x05)
            {
                WriteConsole(0x0D);
                continue;
            }

            bus.Write((ushort)(address + count + 2), input.Value);
            WriteConsole(input.Value);
            count++;
        }

        bus.Write((ushort)(address + 1), (byte)count);
        _pendingLineAddress = null;
        _pendingLineCount = 0;
        return LineReadResult.Completed;
    }

    private void EchoEraseCharacter()
    {
        WriteConsole(0x08);
        WriteConsole((byte)' ');
        WriteConsole(0x08);
    }

    private bool HasInput()
    {
        _pendingInput ??= _consoleIn();
        return _pendingInput is not null;
    }

    private byte? ReadInput()
    {
        while (true)
        {
            var input = ReadRawInput();
            if (input is null) return null;

            if (input == 0x10)
            {
                _printerEcho = !_printerEcho;
                continue;
            }

            if (_ignoreLineFeedAfterCarriageReturn)
            {
                _ignoreLineFeedAfterCarriageReturn = false;
                if (input == 0x0A) continue;
            }

            if (input == 0x0D) _ignoreLineFeedAfterCarriageReturn = true;
            return input;
        }
    }

    private byte? ReadDirectInput()
    {
        var input = ReadRawInput();
        if (input is not null) _ignoreLineFeedAfterCarriageReturn = false;
        return input;
    }

    private byte? ReadRawInput()
    {
        var input = _pendingInput;
        _pendingInput = null;
        return input ?? _consoleIn();
    }

    private void WriteConsole(byte value)
    {
        if (value == 0x09)
        {
            var spaces = 8 - (_consoleColumn & 7);
            for (var index = 0; index < spaces; index++) WriteConsoleOutput((byte)' ');
            _consoleColumn += spaces;
            return;
        }

        WriteConsoleOutput(value);
        TrackConsoleColumn(value);
    }

    private void WriteConsoleOutput(byte value)
    {
        _consoleOut(value);
        if (_printerEcho) _listOut?.Invoke(value);
    }

    private void TrackConsoleColumn(byte value)
    {
        if (value == 0x0D) _consoleColumn = 0;
        else if (value == 0x08) _consoleColumn = Math.Max(0, _consoleColumn - 1);
        else if (value == 0x09) _consoleColumn += 8 - (_consoleColumn & 7);
        else if (value >= 0x20 && value != 0x7F) _consoleColumn++;
    }

    private static void ReturnToCaller(IDebuggableCpu cpu, IBus bus)
    {
        var stackPointer = (ushort)cpu.GetRegister("SP");
        var returnAddress = (ushort)(bus.Read(stackPointer) | (bus.Read((ushort)(stackPointer + 1)) << 8));
        cpu.SetRegister("SP", (ushort)(stackPointer + 2));
        cpu.SetRegister("PC", returnAddress);
    }
}
