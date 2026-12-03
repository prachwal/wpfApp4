using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// COM1 (with the Microsoft mouse), the LPT1 printer and the cassette port. COM1 is the computer's end of a virtual cable
/// (<see cref="SerialSocket"/>): the same peripherals as the other machines, and the consent rules stay with them. The
/// mouse replaces that cable on COM1 while it is fitted. Nothing here opens a host connection on its own.
/// </summary>
public sealed partial class PcEmulatorSession
{
    public const string TapeSlot = "cassette";
    public const string ErrorNoCassette = "Pc_Error_NoCassette";

    /// <summary>The printer profile the LPT1 printer uses (Epson FX-80, the same one the Kaypro uses).</summary>
    public const string PrinterProfileId = "fx80";

    private bool _com1, _serialMouse, _lptPrinter, _cassette;
    private string? _tapePath;
    private string? _printerOutputFile;

    private readonly PrinterHost _printerHost;

    /// <summary>The computer's end of the virtual RS-232 cable on COM1.</summary>
    public SerialSocket SerialSocket { get; } = new();

    public bool HasCom1 => _com1;

    public bool HasSerialMouse => _serialMouse;

    public bool HasLptPrinter => _lptPrinter;

    public bool HasCassette => _cassette;

    /// <summary>The tape file in the cassette deck, or null.</summary>
    public string? TapePath
    {
        get
        {
            lock (_sync) return _tapePath;
        }
    }

    /// <summary>Fits or removes COM1. Removing it also removes the mouse on it. The machine takes the change at the next build.</summary>
    public void SetCom1(bool fitted)
    {
        if (!fitted && _serialMouse) SetCard(ref _serialMouse, false);
        SetCard(ref _com1, fitted);
    }

    /// <summary>Fits or removes the Microsoft mouse on COM1; false when COM1 is not fitted.</summary>
    public bool SetSerialMouse(bool fitted)
    {
        if (fitted && !_com1) return false;
        SetCard(ref _serialMouse, fitted);
        return true;
    }

    /// <summary>Fits or removes the LPT1 printer. The printer host is given the FX-80 profile while it is fitted.</summary>
    public void SetLptPrinter(bool fitted)
    {
        SetCard(ref _lptPrinter, fitted);
        _ = _printerHost.SetPrinter(fitted ? PrinterProfileId : null);
    }

    /// <summary>Fits or removes the cassette deck; a tape in it is ejected when the deck goes.</summary>
    public void SetCassette(bool fitted)
    {
        if (!fitted) EjectTape();
        SetCard(ref _cassette, fitted);
    }

    /// <summary>Host mouse motion and button for the Microsoft mouse; false when it is not fitted.</summary>
    public bool MoveMouse(int deltaX, int deltaY, bool leftButton)
    {
        lock (_sync)
        {
            if (!_serialMouse || !EnsureBuiltUnsafe()) return false;
            if (_build!.Built.Devices.GetValueOrDefault("serial-mouse") is not WpfApp4.Emu.Devices.Pc.MicrosoftSerialMouse mouse) return false;
            mouse.Move(deltaX, deltaY);
            mouse.SetButtons(leftButton, right: false);
            return true;
        }
    }

    /// <summary>Inserts a tape file (read-only file: read-only tape). Refused with <see cref="ErrorNoCassette"/> when the deck is not fitted.</summary>
    public bool LoadTape(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (!_cassette)
            {
                LastError = ErrorNoCassette;
                return false;
            }

            if (!EnsureBuiltUnsafe() || _build!.Bus?.Cassette is null) return false; // the AT has no cassette deck
            bool writable = !new FileInfo(filePath).IsReadOnly;
            try
            {
                MediaLocks.Claim(this, TapeSlot, filePath, writable);
                _build!.Bus!.Cassette!.Insert(filePath, writable);
                _tapePath = Path.GetFullPath(filePath);
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    /// <summary>Deck control: play, stop, rewind, record (needs a writable tape) or eject.</summary>
    public bool TapeControl(string action)
    {
        lock (_sync)
        {
            var deck = _build?.Bus?.Cassette;
            if (deck is null) return false;
            switch (action.ToLowerInvariant())
            {
                case "play": deck.Play(); return true;
                case "stop": deck.Stop(); return true;
                case "rewind": deck.Rewind(); return true;
                case "record":
                    try
                    {
                        deck.Record();
                        return true;
                    }
                    catch (InvalidOperationException)
                    {
                        return false; // read-only tape
                    }
                case "eject": EjectTape(); return true;
                default: return false;
            }
        }
    }

    /// <summary>Stops the tape, closes the file and forgets it.</summary>
    public void EjectTape()
    {
        lock (_sync)
        {
            _build?.Bus?.Cassette?.Eject();
            _tapePath = null;
        }
    }

    // ---- LPT1 printer, through the shared printer host ----

    public PrinterStatus? PrinterStatus => _printerHost.Status is { } status
        ? new PrinterStatus(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed)
        : null;

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();

    public byte[] RawPrintout() => _printerHost.RawPrintout();

    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }

    public void ClearPrintout() => _printerHost.Clear();

    /// <summary>The host file the printer appends to, or null.</summary>
    public string? PrinterOutputFile
    {
        get
        {
            lock (_sync) return _printerOutputFile;
        }
    }

    /// <summary>Also writes printer output to <paramref name="filePath"/> (appended); null detaches. A path that cannot be opened throws.</summary>
    public void SetPrinterOutputFile(string? filePath)
    {
        lock (_sync)
        {
            string? full = string.IsNullOrWhiteSpace(filePath) ? null : Path.GetFullPath(filePath);
            if (full is not null)
            {
                // Opening once proves the file is writable before the program prints, and creates it.
                using (new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { }
            }

            _printerOutputFile = full;
            if (_build?.Bus?.LptPrinter is { } printer) printer.SetOutputPath(full);
        }
    }

    /// <summary>Called after a build: the printer device takes the host's job buffer and the output file again.</summary>
    private void AttachPrinterToBuildUnsafe()
    {
        if (_build?.Bus?.LptPrinter is not { } printer) return;
        printer.CaptureBuffer = _printerHost.Capture;
        printer.SetOutputPath(_printerOutputFile);
    }

    private void AttachPrinter(PrinterProfile? profile, PrintCapture? capture)
    {
        if (_build?.Bus?.LptPrinter is not { } printer) return;
        printer.CaptureBuffer = profile is null ? null : capture;
    }

    /// <summary>Called after a build: the tape goes back into the deck (a rebuilt machine has a new deck).</summary>
    private void ReattachTapeUnsafe()
    {
        if (_tapePath is not { } path || _build?.Bus?.Cassette is not { } deck) return;
        try
        {
            deck.Insert(path, !new FileInfo(path).IsReadOnly);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            _tapePath = null;
            LastError = ex.Message;
        }
    }

    /// <summary>
    /// Serves COM1's cable to the link once per frame. While the mouse is fitted it is the far end of COM1, so the link is
    /// not served on that port.
    /// </summary>
    private void ServeSerialUnsafe()
    {
        var devices = _build?.Built.Devices;
        ISerialMachinePort? port = devices is not null && !devices.ContainsKey("serial-mouse")
            ? devices.GetValueOrDefault("serial-line") as ISerialMachinePort
            : null;
        SerialSocket.Serve(port);
    }

    private void OnPrinterHostChangedInternal() => PrinterChanged?.Invoke(this, EventArgs.Empty);

    public event EventHandler? PrinterChanged;
}
