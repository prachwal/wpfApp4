using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Pet.Ieee;

/// <summary>
/// Magistrala IEEE-488 Commodore PET-a. Model linii zgodny z VICE 3.10:
/// <c>src/pet/petvia.c</c> (NRFD na PB1, ATN na PB2, odczyt PB7/PB6/PB0 = DAV/NRFD/NDAC, aktywny niski),
/// <c>src/pet/petpia2.c</c> (DIO na porcie A/B, NDAC na CA2, DAV na CB2) oraz maszyna stanów urządzenia
/// z <c>src/parallel/parallel.c</c> (WaitATN, In1, In2, Out1, Out1a, Out2).
/// </summary>
public sealed class PetIeeeBus : IDevice
{
    private enum State { WaitAtn, In1, In2, OldPet, Out1, Out1a, Out2 }

    /// <summary>Wpis śladu magistrali (diagnostyka i testy).</summary>
    public readonly record struct TraceEntry(string Type, string Text);

    private const int MaxTraceEntries = 400;
    private readonly List<IIeeeDevice> _devices = [];
    private readonly List<TraceEntry> _trace = [];
    private readonly Dictionary<TalkByteKey, TalkByte> _pendingTalkBytes = [];

    // Linie sterownika (PET): true = zejście do masy (stan aktywny).
    private bool _atn;
    private bool _controllerDav;
    private bool _controllerNrfd;
    private bool _controllerNdac;

    // Linie urządzenia (napędu).
    private bool _deviceDav;
    private bool _deviceNrfd;
    private bool _deviceNdac;
    private bool _deviceEoi;

    /// <summary>Linie DIO - aktywne nisko, jak <c>parallel_bus</c> w VICE (0 = bit zajęty).</summary>
    private byte _bus = 0xFF;

    private State _state = State.WaitAtn;
    private IIeeeDevice? _listenerDevice;
    private IIeeeDevice? _talkerDevice;
    private byte _listenerSa;
    private byte _talkerSa;
    private TalkByteKey? _offeredTalkByte;

    private readonly record struct TalkByteKey(IIeeeDevice Device, byte SecondaryAddress);

    private readonly record struct TalkByte(byte Value, bool Eoi);

    public bool Atn => _atn;

    public string Name => "PET IEEE-488";

    public void Advance(long cycles) { }

    public bool Dav => _controllerDav || _deviceDav;

    public bool Nrfd => _controllerNrfd || _deviceNrfd;

    public bool Ndac => _controllerNdac || _deviceNdac;

    /// <summary>Linia EOI: ostatni bajt pliku (PET czyta ją na PIA1 PA6).</summary>
    public bool Eoi => _deviceEoi;

    /// <summary>Stan maszyny stanów (diagnostyka).</summary>
    public string StateName => _state.ToString();

    public void AttachDevice(IIeeeDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _devices.Add(device);
    }

    public void DetachDevice(IIeeeDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (ReferenceEquals(_listenerDevice, device)) _listenerDevice = null;
        if (ReferenceEquals(_talkerDevice, device)) _talkerDevice = null;
        _devices.Remove(device);
    }

    public IReadOnlyList<TraceEntry> GetTraceLog() => _trace;

    public void Reset()
    {
        _atn = false;
        _controllerDav = false;
        _controllerNrfd = false;
        _controllerNdac = false;
        _deviceDav = false;
        _deviceNrfd = false;
        _deviceNdac = false;
        _deviceEoi = false;
        _bus = 0xFF;
        _state = State.WaitAtn;
        _listenerDevice = null;
        _talkerDevice = null;
        foreach (var device in _devices) device.ResetChannels();
        _listenerSa = 0;
        _talkerSa = 0;
        _offeredTalkByte = null;
        _pendingTalkBytes.Clear();
        _trace.Clear();
    }

    // --- Strona sterownika (PET) ---

    /// <summary>ATN z VIA PB2: aktywny niski (PB2 = 0 => ATN zajęte).</summary>
    public void SetAtn(bool asserted)
    {
        if (_atn == asserted) return;
        _atn = asserted;
        Trace("LINE", $"ATN {(asserted ? "zajęte" : "zwolnione")}");
        if (asserted) { EnterIn1(); RunTransitions(Line.Atn, true); }
        else OnAtnReleased();
    }

    /// <summary>DAV z PIA2 CB2 (CRB $34 = zajęte, $3C = zwolnione).</summary>
    public void SetControllerDav(bool asserted) => ChangeLine(ref _controllerDav, asserted, "DAV", Line.Dav);

    /// <summary>NRFD z VIA PB1 (PET też tę linię wystawia; aktywna nisko).</summary>
    public void SetControllerNrfd(bool asserted) => ChangeLine(ref _controllerNrfd, asserted, "NRFD*", Line.Nrfd);

    /// <summary>NDAC z PIA2 CA2 (CRA $34 = zajęte, $3C = zwolnione) - sterownik potwierdza odbiór w trybie TALK.</summary>
    public void SetControllerNdac(bool asserted) => ChangeLine(ref _controllerNdac, asserted, "NDAC*", Line.Ndac);

    /// <summary>Zapis bajtu danych (PIA2 port B) - na magistrali leży wartość zapisana, urządzenie ją neguje.</summary>
    public void WriteData(byte value)
    {
        _bus = value;
        Trace("DIO", $"PET → ${value:X2}");
    }

    /// <summary>Odczyt bajtu danych (PIA2 port A) - surowy stan magistrali, KERNAL neguje go sam.</summary>
    public byte ReadData() => _bus;

    /// <summary>
    /// Wejście VIA port B widziane przez KERNAL: bit7 = DAV, bit6 = NRFD, bit0 = NDAC (1 = linia zwolniona),
    /// bit5 = display enable (poza ekranem 0) - jak <c>read_prb</c> w VICE.
    /// </summary>
    public byte ReadViaPortB(bool displayOnScreen = true)
    {
        var value = 0xFF;
        if (Dav) value &= 0x7F;
        if (Nrfd) value &= 0xBF;
        if (Ndac) value &= 0xFE;
        if (!displayOnScreen) value &= 0xDF;
        return (byte)value;
    }

    // --- Maszyna stanów urządzenia (VICE parallel.c) ---

    private void ChangeLine(ref bool line, bool asserted, string name, Line which)
    {
        if (line == asserted) return;
        line = asserted;
        Trace("LINE", $"{name} {(asserted ? "zajęte" : "zwolnione")}");
        RunTransitions(which, asserted);
    }

    private enum Line { Atn, Dav, Nrfd, Ndac }

    private void SetDeviceNrfd(bool asserted) => ChangeLine(ref _deviceNrfd, asserted, "NRFD", Line.Nrfd);

    private void SetDeviceNdac(bool asserted) => ChangeLine(ref _deviceNdac, asserted, "NDAC", Line.Ndac);

    private void SetDeviceDav(bool asserted) => ChangeLine(ref _deviceDav, asserted, "DAV*", Line.Dav);

    private void SetDeviceEoi(bool asserted)
    {
        if (_deviceEoi == asserted) return;
        _deviceEoi = asserted;
        Trace("LINE", $"EOI {(asserted ? "zajęte" : "zwolnione")}");
    }

    /// <summary>
    /// Reakcja na konkretne przejście linii, zgodnie z tabelą stanów z VICE <c>parallel.c</c>.
    /// ATN obsługiwany jest w <see cref="SetAtn"/>, tutaj przejścia DAV/NDAC/NRFD.
    /// </summary>
    private void RunTransitions(Line line, bool asserted)
    {
        switch (_state)
        {
            case State.In1:
                if (line == Line.Dav && asserted) OnDavInListening();
                return;

            case State.In2:
                if (line == Line.Dav && !asserted) OnDavReleasedAfterByte();
                return;

            case State.OldPet:
                if (line == Line.Ndac && asserted) EnterOut1();
                return;

            case State.Out1:
                if (line == Line.Nrfd && !asserted) PushTalkByte();
                return;

            case State.Out1a:
                if (line == Line.Nrfd && asserted) _state = State.Out2;
                else if (line == Line.Ndac && !asserted) ResetBus();
                return;

            case State.Out2:
                if (line == Line.Ndac && !asserted) OnControllerAcceptedByte();
                return;
        }
    }

    /// <summary>
    /// Zwolnienie ATN (VICE <c>In1_ATN_false</c>): słuchający zostaje w In1, mówiący przechodzi w Out1,
    /// a gdy nie ma adresata - magistrala wraca do WaitATN.
    /// </summary>
    private void OnAtnReleased()
    {
        switch (_state)
        {
            case State.In1 when _listenerDevice is not null:
                return;

            case State.In1 when _talkerDevice is not null:
                ResetLines();
                // PET 3032/4032 nie wystawia NDAC przed zwolnieniem ATN (quirk OldPet z parallel.c).
                if (!Ndac)
                {
                    _state = State.OldPet;
                    return;
                }
                EnterOut1();
                return;

            default:
                ResetBus();
                return;
        }
    }

    /// <summary>Tylko stan linii (bez adresacji): przerwana transmisja wraca do stanu spoczynku.</summary>
    private void ResetLines()
    {
        _offeredTalkByte = null;
        _bus = 0xFF;
        _deviceDav = false;
        _deviceEoi = false;
        _deviceNrfd = false;
        _deviceNdac = false;
        _state = State.WaitAtn;
    }

    private void ResetBus()
    {
        ResetLines();
        _listenerDevice = null;
        _talkerDevice = null;
        Trace("BUS", "reset");
    }

    /// <summary>ATN zajęte: urządzenie czeka na komendy (NDAC zajęte, NRFD zwolnione, DAV/EOI zwolnione).</summary>
    private void EnterIn1()
    {
        _offeredTalkByte = null;
        _state = State.In1;
        _deviceNdac = true;
        _deviceDav = false;
        _deviceEoi = false;
        _deviceNrfd = false;
        _bus = 0xFF;
        Trace("BUS", "In1");
    }

    /// <summary>Tryb TALK: urządzenie gotowe do wysyłania bajtów (VICE <c>Out1</c>).</summary>
    private void EnterOut1()
    {
        _state = State.Out1;
        _deviceDav = false;
        _deviceEoi = false;
        _deviceNdac = false;
        _deviceNrfd = false;
        _bus = 0xFF;
        Trace("BUS", "Out1");
        if (!Nrfd) PushTalkByte();
    }

    /// <summary>DAV zajęte przy ATN (komenda) albo bez ATN (bajt danych): odbiór bajtu i potwierdzenie.</summary>
    private void OnDavInListening()
    {
        _state = State.In2;
        _deviceNrfd = true;
        var data = (byte)(_bus ^ 0xFF);
        _deviceNdac = false;
        if (_atn)
        {
            ProcessCommandByte(data);
        }
        else
        {
            Trace("RX", $"→ napęd ${data:X2}");
            _listenerDevice?.Write(data);
        }
    }

    /// <summary>Koniec bajtu (DAV zwolnione): urządzenie znów gotowe (NDAC zajęte, NRFD zwolnione).</summary>
    private void OnDavReleasedAfterByte()
    {
        _state = State.In1;
        _deviceNdac = true;
        _deviceNrfd = false;
    }

    /// <summary>Sterownik gotowy na bajt (NRFD zwolnione): urządzenie wystawia kolejny bajt i DAV.</summary>
    private void PushTalkByte()
    {
        var device = _talkerDevice;
        if (device is null)
        {
            ResetBus();
            return;
        }

        var key = new TalkByteKey(device, _talkerSa);
        if (!_pendingTalkBytes.TryGetValue(key, out var pending))
        {
            if (!device.TryRead(out var value))
            {
                _deviceDav = false;
                _deviceEoi = false;
                _bus = 0xFF;
                _state = State.Out1a;
                return;
            }

            pending = new TalkByte(value, device.Eoi);
            _pendingTalkBytes.Add(key, pending);
        }

        _offeredTalkByte = key;
        _bus = (byte)(pending.Value ^ 0xFF);
        _deviceEoi = pending.Eoi;
        _deviceDav = true;
        _state = State.Out1a;
        Trace("TX", $"napęd → ${pending.Value:X2}{(pending.Eoi ? " (EOI)" : string.Empty)}");
    }

    /// <summary>Sterownik potwierdził odbiór (NDAC zwolnione): koniec bajtu i przygotowanie następnego.</summary>
    private void OnControllerAcceptedByte()
    {
        if (_offeredTalkByte is { } key)
            _pendingTalkBytes.Remove(key);
        _offeredTalkByte = null;
        _deviceDav = false;
        _deviceEoi = false;
        _bus = 0xFF;
        _state = State.Out1;
    }

    // --- Adresacja i komendy IEEE-488 ---

    private void ProcessCommandByte(byte command)
    {
        Trace("CMD", $"${command:X2}");
        switch (command)
        {
            case >= 0x20 and <= 0x3E:
                _listenerDevice = FindDevice(command & 0x1F);
                Trace("CMD", $"LISTEN {command & 0x1F} ({(_listenerDevice is null ? "brak" : "jest")})");
                break;

            case 0x3F:
                _listenerDevice?.EndTransfer();
                _listenerDevice = null;
                break;

            case >= 0x40 and <= 0x5E:
                _talkerDevice = FindDevice(command & 0x1F);
                Trace("CMD", $"TALK {command & 0x1F} ({(_talkerDevice is null ? "brak" : "jest")})");
                break;

            case 0x5F:
                _talkerDevice?.EndTransfer();
                _talkerDevice = null;
                break;

            case >= 0x60 and <= 0x7F:
                _listenerSa = (byte)(command & 0x0F);
                _talkerSa = (byte)(command & 0x0F);
                _listenerDevice?.SelectChannel(_listenerSa);
                _talkerDevice?.SelectChannel(_talkerSa);
                break;

            case >= 0xE0 and <= 0xEF:
                _listenerDevice?.CloseFile((byte)(command & 0x0F));
                break;

            case >= 0xF0 and <= 0xFF:
                _listenerSa = (byte)(command & 0x0F);
                _listenerDevice?.OpenName(_listenerSa);
                break;
        }
    }

    private IIeeeDevice? FindDevice(int primaryAddress) =>
        _devices.FirstOrDefault(device => device.PrimaryAddress == primaryAddress);

    private void Trace(string type, string text)
    {
        _trace.Add(new TraceEntry(type, text));
        if (_trace.Count > MaxTraceEntries) _trace.RemoveRange(0, _trace.Count - MaxTraceEntries);
    }
}
