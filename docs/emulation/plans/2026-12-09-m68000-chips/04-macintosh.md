# Apple Macintosh 128K / 512K / Plus (`macintosh`)

## Stan

plan. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md). Opis: [macintosh-classic.md](../../macintosh-classic.md).

Projekt: `src/Emulation/WpfApp4.Emu.Machines.Macintosh`. **Brak ROM-ów** (`roms/macintosh/mac-128k.rom`,
`mac-512k.rom`, `mac-plus.rom`); bez nich nie deklaruj, że coś działa z systemem. Źródła: Inside Macintosh
(Hardware), Guide to the Macintosh Family Hardware. VIA to wspólna klasa `Via6522` (`SetCa1`, `SetCb1`, `SetCa2`,
`SetCb2`, `Irq`). Przerwania: VIA = poziom 1, SCC = poziom 2, autowektory.

## M1. Przerwania obrazu i sekundy

**Pliki:** `MacintoshMachine.cs`, `MacViaClock.cs`, `MacintoshBus.cs`.

Raster: 370 lines x 352 CPU cycles. HBlank drives PB6; VBlank from line 342 drives CA1. CA2 second tick is not connected yet.

- [x] Testy bez ROM-u: PB6 odwzorowuje HBlank, CA1 zglasza VBlank przez VIA, a IFR kasuje sie po potwierdzeniu.
- [x] CA2: wejście `1 SEC CLKOUT` zgłasza przerwanie VIA raz na 7 833 600 cykli CPU; testy sprawdzają oba zbocza PCR, IER oraz przywracanie reszty zegara bez ROM-u. VIA wybiera zbocze, a emulator emituje krótki impuls w chwili tyku; czas trwania/polaryzacja elektryczna 1SEC nie są modelowane.

**[ZE ŹRÓDEŁ]** [Macintosh 128K/512K Technical Information](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/macintosh/Mac%20Hardware%20Info%20-%20Mac%20128K.pdf#page=31) podaje przerwanie CA2 raz na sekundę; [Macintosh Hardware Memory Map](https://mirrors.apple2.org.za/www.bitsavers.org/pdf/apple/mac/prototypes/1983_Twiggy/Macintosh_Hardware_Memory_Map_19830413.pdf#page=16) wiąże CA2 z `1 SEC CLKOUT` i IFR bit 0.

## M2. Zegar i PRAM

Port B VIA: PB0 dane, PB1 zegar, PB2 włączenie (aktywne zero). Sekundy od 1904-01-01, 20 bajtów PRAM (Plus: 256).
Bajt komendy: bit 7 = odczyt, bity 6–2 rejestr, bity 1–0 = `01`. Odczyt sekund: `$81 $85 $89 $8D`; zabezpieczenie
zapisu: komenda `$35`.

- [ ] Testy bit po bicie: zapis i odczyt PRAM, sekundy, zabezpieczenie. PRAM w migawce i zachowany po resecie.

## M3. SCC i mysz (wymaga S3)

Odczyt od `$9FFFF8` (tylko parzyste): +0 sterowanie B, +2 sterowanie A, +4 dane B, +6 dane A. Zapis od `$BFFFF9`
(tylko nieparzyste), ta sama kolejność. Mysz: ruch X = przerwanie DCD kanału A, kierunek na PB4; ruch Y = DCD kanału B,
kierunek na PB5; przycisk PB3 (0 = wciśnięty).

- [x] Bazowa ścieżka SCC: rejestry kanałów A/B mają źródłowo potwierdzone adresy i lane; testy bez ROM-u sprawdzają
  odczyt/zapis, autowektor IPL2 oraz reset i snapshot.
- [ ] Port szeregowy SCC podłączony do wspólnego `SerialPortViewModel`/panelu; obecny etap udostępnia tylko układ i
  rejestry, bez transportu hosta.
- [ ] Mysz: sekwencja kwadraturowa dla czterech kierunków; duży ruch jest dawkowany tak, żeby program zdążył
  obsłużyć każdy impuls; `IHostMouseSink` i ukrywanie kursora.

## M4. Klawiatura

Przez rejestr przesuwny VIA, zegar daje klawiatura (CB1), dane na CB2. Komendy: `$10` Inquiry, `$14` Instant,
`$16` Model, `$36` Test. Odpowiedzi: `$7B` nic, `$7D` test w porządku, `$77` błąd. Kod klawisza: bit 7 = puszczenie.
**[ZE ŹRÓDŁA]** tabela kodów i czas oczekiwania Inquiry.

- [ ] Testy na poziomie rejestrów VIA: Inquiry z klawiszem i bez; Test; kolejka klawiszy; `send_text`.

## M5. Dźwięk do głośników

Próbki już powstają (`MacVideoAudio`, 22254 Hz). Podłącz do odtwarzacza i WAV; dołóż skalę głośności z VIA PA0–PA2
**[ZE ŹRÓDŁA]** (wcześniejszy plan celowo tego nie robił, więc najpierw potwierdzenie).

- [ ] Testy: PB7 wycisza; głośność skaluje; WAV ma 22254 Hz.

## M6. IWM i stacja dyskietek

**Pliki:** nowe `MacIwm.cs`, `MacSonyDrive.cs`, `MacDiskImage.cs`; moduł i MCP `emulator_media`.

Linie stanu IWM pod `$DFE1FF + n*$200`, n = 0..15: CA0 wył./wł., CA1, CA2, LSTRB, ENABLE, wybór napędu, Q6, Q7.
Wybór rejestru napędu także linią SEL (VIA PA5). Dysk 400K/800K: 80 ścieżek, pięć stref po 16 ścieżek z 12, 11, 10, 9,
8 sektorami po 512 + 12 bajtów znaczników, kodowanie GCR. Formaty: surowy `.dsk`/`.img` (409600, 819200) i DiskCopy
4.2 `.dc42` (nagłówek 84 bajty: nazwa 64, długość danych `$40`, długość znaczników `$44`, sumy `$48` i `$4C`, format
`$50`/`$51`, `$0100` pod `$52`; suma: dodaj słowo big-endian i obróć wynik o 1 w prawo).

- [ ] **[ZE ŹRÓDŁA]** rejestry napędu Sony i tabela GCR, w tym suma kontrolna sektora.
- [ ] Testy: kodowanie i dekodowanie sektora w obie strony; strefy; suma DC42; zła suma = odmowa z komunikatem.
- [ ] Ochrona plików jak w pozostałych napędach.

**Odbiór (wymaga ROM-u):** ekran z migającą dyskietką, potem start z obrazu Systemu.

## M7. Mac Plus: SCSI i 4 MiB (po M6)

NCR 5380 od `$580000`, rejestr co `$10`, zapis pod adresem nieparzystym. **[ZE ŹRÓDŁA]** fazy magistrali. Polecenia:
test unit ready, inquiry, read(6), write(6), read capacity; obraz `.hda`.

- [ ] Testy faz i sektorów; profil 4 MiB; ochrona pliku.
