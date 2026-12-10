using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Devices.Sid;

namespace WpfApp4.Emu.Music.Sid;

/// <summary>
/// Mini-C64 dla plików PSID/RSID (bez ROM-ów Commodore): 64 KiB RAM, port procesora $00/$01 z bankowaniem, VIC-II ograniczony do rastra,
/// CIA1 ($DC00), CIA2 ($DD00) i 1–3 układy SID. Zamiast KERNAL ROM jest kilka krótkich procedur-zaślepek w miejscach, w które programy
/// najczęściej skaczą (wejście IRQ $FF48 → JMP ($0314), wyjście $EA31/$EA7E/$EA81, NMI $FE43/$FE47/$FEBC) oraz wektory $FFFA–$FFFF.
/// Gdy $01 odsłania KERNAL, odczyt tych adresów zwraca zaślepkę, a reszta obszaru $E000–$FFFF — RAM; przy KERNAL wyłączonym wszystko jest RAM-em.
/// </summary>
internal sealed class PsidMachine : IBus
{
    private readonly byte[] _ram = new byte[0x10000];
    private readonly byte[] _colorRam = new byte[0x400];
    private readonly byte[] _kernal = new byte[0x2000];
    private readonly bool[] _kernalDefined = new bool[0x2000];
    private readonly ushort[] _sidAddresses;
    private byte _ddr;
    private byte _port;
    private int _bank;

    public PsidMachine(PsidHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        Header = header;
        var timing = C64RegionTiming.For(header.Clock == SidClock.Ntsc); // norma z nagłówka pliku, liczby z jednego miejsca
        double clockHz = timing.ClockHz;
        ClockHz = clockHz;
        Vic = new PsidVic(timing);
        var ciaClock = header.Clock == SidClock.Ntsc ? C64SystemClock.Ntsc : C64SystemClock.Pal;
        Cia1 = new Cia6526(ciaClock);
        Cia2 = new Cia6526(ciaClock);
        Sids = header.Models.Select(model => new Mos6581Sid(model, clockHz)).ToArray();
        _sidAddresses = [.. header.SidAddresses];
        BuildKernalStub();
        Reset();
    }

    public PsidHeader Header { get; }

    public double ClockHz { get; }

    public PsidVic Vic { get; }

    public Cia6526 Cia1 { get; }

    public Cia6526 Cia2 { get; }

    public Mos6581Sid[] Sids { get; }

    /// <summary>Stan pamięci jak po starcie KERNAL: wyczyszczony RAM, $00=$2F, $01=$37, wektory $0314–$0319, timer A CIA1 ~60 Hz z przerwaniem, dane utworu pod adresem ładowania.</summary>
    public void Reset()
    {
        Array.Clear(_ram);
        Array.Clear(_colorRam);
        _ddr = 0x2F;
        _port = 0x37;
        UpdateBank();
        _ram[0] = _ddr;
        _ram[1] = _port;
        WriteWord(0x0314, 0xEA31); // IRQ
        WriteWord(0x0316, 0xFE66); // BRK
        WriteWord(0x0318, 0xFE47); // NMI
        _ram[0x02A6] = Header.Clock == SidClock.Pal ? (byte)1 : (byte)0; // flaga PAL/NTSC odczytywana przez wiele programów
        Header.Data.CopyTo(_ram, Header.LoadAddress);

        Vic.Reset();
        Cia1.Reset();
        Cia2.Reset();
        foreach (var sid in Sids) sid.Reset();

        // KERNAL: CIA1 timer A ≈ 60 Hz (PAL $4025, NTSC $4295), ciągły, z przerwaniem.
        int timer = C64RegionTiming.For(Header.Clock == SidClock.Ntsc).KernalTimerA;
        Cia1.Write(0x04, (byte)timer);
        Cia1.Write(0x05, (byte)(timer >> 8));
        Cia1.Write(0x0D, 0x81);
        Cia1.Write(0x0E, 0x11);
        Cia2.Write(0x0D, 0x7F);
    }

    /// <summary>Odczyt RAM bez bankowania i skutków ubocznych (diagnostyka).</summary>
    public byte PeekRam(ushort address) => _ram[address];

    public void PokeRam(ushort address, byte value) => _ram[address] = value;

    /// <summary>Ustawia port $01 tak, jak zrobiłby to sterownik sidplay przed wywołaniem init/play.</summary>
    public void SetBankRegister(byte value)
    {
        _port = value;
        _ram[1] = value;
        UpdateBank();
    }

    public byte Read(uint address)
    {
        address &= 0xFFFF;
        if (address >= 0xD000)
        {
            if (address < 0xE000)
            {
                if (IoVisible) return ReadIo(address);
            }
            else if ((_bank & 2) != 0)
            {
                var offset = address - 0xE000;
                if (_kernalDefined[offset]) return _kernal[offset];
            }

            return _ram[address];
        }

        if (address > 1) return _ram[address];
        return address == 0 ? _ddr : (byte)((_port & _ddr) | (~_ddr & 0xD7));
    }

    public void Write(uint address, byte value)
    {
        address &= 0xFFFF;
        if (address is >= 0xD000 and < 0xE000 && IoVisible)
        {
            WriteIo(address, value);
            return;
        }

        _ram[address] = value;
        if (address > 1) return;
        if (address == 0) _ddr = value; else _port = value;
        UpdateBank();
    }

    // I/O widoczne, gdy LORAM lub HIRAM = 1 i CHAREN = 1.
    private bool IoVisible => (_bank & 3) != 0 && (_bank & 4) != 0;

    private void UpdateBank() => _bank = (_port | ~_ddr) & 7;

    private byte ReadIo(uint address)
    {
        if (TryFindSid(address, out var sid)) return sid.Read(address & 0x1F);
        return (address >> 8) switch
        {
            >= 0xD0 and <= 0xD3 => Vic.Read((int)address),
            >= 0xD8 and <= 0xDB => (byte)(_colorRam[address & 0x3FF] | 0xF0),
            0xDC => Cia1.Read((ushort)(address & 0x0F)),
            0xDD => Cia2.Read((ushort)(address & 0x0F)),
            _ => 0,
        };
    }

    private void WriteIo(uint address, byte value)
    {
        if (TryFindSid(address, out var sid))
        {
            sid.Write(address & 0x1F, value);
            return;
        }

        switch (address >> 8)
        {
            case >= 0xD0 and <= 0xD3: Vic.Write((int)address, value); break;
            case >= 0xD8 and <= 0xDB: _colorRam[address & 0x3FF] = (byte)(value & 0x0F); break;
            case 0xDC: Cia1.Write((ushort)(address & 0x0F), value); break;
            case 0xDD: Cia2.Write((ushort)(address & 0x0F), value); break;
        }
    }

    // Dodatkowe SID-y mają pierwszeństwo w swoim 32-bajtowym oknie; pierwszy SID zajmuje całe $D400–$D7FF (lustra co 32 B).
    private bool TryFindSid(uint address, out Mos6581Sid sid)
    {
        for (var index = 1; index < _sidAddresses.Length; index++)
        {
            if ((address & 0xFFE0) == _sidAddresses[index])
            {
                sid = Sids[index];
                return true;
            }
        }

        sid = Sids[0];
        return address is >= 0xD400 and < 0xD800;
    }

    private void WriteWord(int address, int value)
    {
        _ram[address] = (byte)value;
        _ram[address + 1] = (byte)(value >> 8);
    }

    private void BuildKernalStub()
    {
        // $FF48: wejście IRQ/BRK jak w KERNAL — zachowuje A, X, Y i skacze przez ($0316) dla BRK albo ($0314) dla IRQ.
        Stub(0xFF48, 0x48, 0x8A, 0x48, 0x98, 0x48, 0xBA, 0xBD, 0x04, 0x01, 0x29, 0x10, 0xF0, 0x03, 0x6C, 0x16, 0x03, 0x6C, 0x14, 0x03);
        // $EA31: domyślna obsługa IRQ (bez klawiatury i zegara) → $EA7E: kasuje przerwanie CIA1, $EA81: odtwarza rejestry i RTI.
        Stub(0xEA31, 0x4C, 0x7E, 0xEA);
        Stub(0xEA7E, 0xAD, 0x0D, 0xDC, 0x68, 0xA8, 0x68, 0xAA, 0x68, 0x40);
        // $FE66: BRK → powrót jak z IRQ.
        Stub(0xFE66, 0x4C, 0x81, 0xEA);
        // $FE43: wejście NMI → JMP ($0318); $FE47: domyślna obsługa NMI (kasuje CIA2) → $FEBC: odtwarza rejestry i RTI.
        Stub(0xFE43, 0x78, 0x6C, 0x18, 0x03);
        Stub(0xFE47, 0x48, 0x8A, 0x48, 0x98, 0x48, 0xAD, 0x0D, 0xDD, 0x4C, 0xBC, 0xFE);
        Stub(0xFEBC, 0x68, 0xA8, 0x68, 0xAA, 0x68, 0x40);
        // $FCE2: RESET — pętla w miejscu (programy PSID nie powinny tu trafić).
        Stub(0xFCE2, 0x4C, 0xE2, 0xFC);
        Stub(0xFFFA, 0x43, 0xFE, 0xE2, 0xFC, 0x48, 0xFF);
    }

    private void Stub(int address, params byte[] code)
    {
        for (var index = 0; index < code.Length; index++)
        {
            _kernal[address - 0xE000 + index] = code[index];
            _kernalDefined[address - 0xE000 + index] = true;
        }
    }
}
