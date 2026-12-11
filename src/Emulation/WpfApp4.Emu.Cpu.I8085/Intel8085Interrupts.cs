namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>
/// Stan przerwań i linii szeregowych 8085 (Intel MCS-85 User's Manual): maski, zatrzaski, wejścia TRAP/RST 7.5/6.5/5.5, SOD,
/// oraz układ bajtów RIM/SIM. Priorytet: TRAP > RST 7.5 > RST 6.5 > RST 5.5 (INTR obsługuje klasa bazowa 8080).
/// </summary>
internal struct Intel8085Interrupts
{
    /// <summary>Bity bajtu stanu zarezerwowane w migawce; ustawione oznaczają uszkodzony stan.</summary>
    public const byte ReservedBits = 0xE0;

    public byte Masks; // układ SIM/RIM: bit 0 maska 5.5, bit 1 maska 6.5, bit 2 maska 7.5
    public bool Sod, Trap, Pulse, TrapLevel, Rst75, Rst75Level, Rst65, Rst55;

    // IE sprzed TRAP w bicie 3 RIM. Wywnioskowane, nie przepisane z manuala: MCS-85 mówi, że RIM bit 3 pokazuje przerzutnik IE i że TRAP
    // jest niemaskowalny; że obsługa TRAP wyłącza IE a RIM zwraca stan sprzed niej, wynika z polecenia projektu. Zapamiętany stan
    // żyje do pierwszego EI, DI lub innej obsłużonej akceptacji przerwania; potem RIM czyta bieżące IE.
    public bool TrapSaved, IeSaved;

    /// <summary>Żądanie czeka: TRAP z linii (<see cref="Trap"/>) lub z <c>RaiseNmi</c> (<see cref="Pulse"/>), albo RST x.5.</summary>
    public readonly bool Requests => Trap || Pulse || Rst75 || Rst65 || Rst55;

    /// <summary>RESET IN: maski 5.5/6.5/7.5 ustawione, zatrzask 7.5, TRAP i SOD skasowane (poziomy wejść zostają).</summary>
    public void Reset()
    {
        Masks = 7;
        Sod = Trap = Pulse = Rst75 = TrapSaved = false;
    }

    /// <summary>
    /// TRAP: zbocze narastające zatrzaskuje żądanie, opadnięcie przed obsługą je kasuje (MCS-85: zbocze i poziom).
    /// Opadnięcie linii nie kasuje impulsu z <c>RaiseNmi</c>: ten nie ma linii, więc czeka na obsługę.
    /// </summary>
    public void SetTrap(bool level)
    {
        if (level && !TrapLevel) Trap = true;
        else if (!level) Trap = false;
        TrapLevel = level;
    }

    /// <summary>RST 7.5: zbocze narastające zatrzaskuje żądanie także przy masce; kasują je obsługa, SIM bit 4 i reset.</summary>
    public void SetRst75(bool level)
    {
        if (level && !Rst75Level) Rst75 = true;
        Rst75Level = level;
    }

    /// <summary>Wektor najwyższego dozwolonego żądania albo 0; TRAP nie zależy od IE ani masek.</summary>
    public readonly int Vector(bool ie) =>
        Trap || Pulse ? 0x24
        : !ie ? 0
        : Rst75 && (Masks & 4) == 0 ? 0x3C
        : Rst65 && (Masks & 2) == 0 ? 0x34
        : Rst55 && (Masks & 1) == 0 ? 0x2C
        : 0;

    /// <summary>Zdejmuje obsłużone żądanie; przy TRAP zapamiętuje IE sprzed przerwania.</summary>
    public void Accept(int vector, bool ie)
    {
        TrapSaved = vector == 0x24;
        if (TrapSaved) { Trap = Pulse = false; IeSaved = ie; }
        else if (vector == 0x3C) Rst75 = false;
    }

    /// <summary>RIM: bity 0-2 maski, 3 IE (po TRAP do pierwszego EI/DI: stan sprzed TRAP), 4-6 oczekujące 5.5/6.5/7.5, 7 SID.</summary>
    public readonly byte Rim(bool ie, bool sid) =>
        (byte)(Masks | ((TrapSaved ? IeSaved : ie) ? 8 : 0) | (Rst55 ? 0x10 : 0) | (Rst65 ? 0x20 : 0) | (Rst75 ? 0x40 : 0) | (sid ? 0x80 : 0));

    /// <summary>SIM: bit 3 MSE zezwala na zmianę masek, bit 4 kasuje zatrzask 7.5, bit 6 SOE zezwala na zapis SOD (bit 7).</summary>
    public void Sim(byte a)
    {
        if ((a & 8) != 0) Masks = (byte)(a & 7);
        if ((a & 0x10) != 0) Rst75 = false;
        if ((a & 0x40) != 0) Sod = (a & 0x80) != 0;
    }

    // Układ migawki: bajt 1 = maski, SOD, Trap, Rst75, Rst65, Rst55; bajt 2 = poziomy TRAP/7.5, TrapSaved, IeSaved, Pulse (bit 4), bity 5-7 zarezerwowane.
    // Bit 4 bajtu 2 znaczył wcześniej "Owned" (usunięte w poprawce 1); migawki 8085 nie są jeszcze nigdzie zapisywane, więc bez podbijania wersji.
    public readonly (byte, byte) Pack() =>
        ((byte)(Masks | (Sod ? 8 : 0) | (Trap ? 16 : 0) | (Rst75 ? 32 : 0) | (Rst65 ? 64 : 0) | (Rst55 ? 128 : 0)),
         (byte)((TrapLevel ? 1 : 0) | (Rst75Level ? 2 : 0) | (TrapSaved ? 4 : 0) | (IeSaved ? 8 : 0) | (Pulse ? 16 : 0)));

    public void Unpack(byte a, byte b)
    {
        Masks = (byte)(a & 7);
        (Sod, Trap, Rst75, Rst65, Rst55) = ((a & 8) != 0, (a & 16) != 0, (a & 32) != 0, (a & 64) != 0, (a & 128) != 0);
        (TrapLevel, Rst75Level, TrapSaved, IeSaved, Pulse) = ((b & 1) != 0, (b & 2) != 0, (b & 4) != 0, (b & 8) != 0, (b & 16) != 0);
    }
}
