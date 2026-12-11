# Apple Macintosh 128K / 512K / Plus (`macintosh`)

## Stan

W toku. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md). Opis: [macintosh-classic.md](../../macintosh-classic.md).

Projekt: `src/Emulation/WpfApp4.Emu.Machines.Macintosh`. **Brak ROM-ów** (`roms/macintosh/mac-128k.rom`,
`mac-512k.rom`, `mac-plus.rom`); bez nich nie deklaruj, że coś działa z systemem. Źródła: Inside Macintosh
(Hardware), Guide to the Macintosh Family Hardware. VIA to wspólna klasa `Via6522` (`SetCa1`, `SetCb1`, `SetCa2`,
`SetCb2`, `Irq`). Przerwania: VIA = poziom 1, SCC = poziom 2, autowektory.

## M1. Przerwania obrazu i sekundy

**Pliki:** `MacintoshMachine.cs`, `MacViaClock.cs`, `MacintoshBus.cs`.

Raster: 370 lines × 352 CPU cycles. HBlank drives PB6; VBlank from line 342 drives CA1; CA2 receives a one-second pulse (see below).

- [x] Testy bez ROM-u: PB6 odwzorowuje HBlank, CA1 zglasza VBlank przez VIA, a IFR kasuje sie po potwierdzeniu.
- [x] CA2: wejście `1 SEC CLKOUT` zgłasza przerwanie VIA raz na 7 833 600 cykli CPU; testy sprawdzają oba zbocza PCR, IER oraz przywracanie reszty zegara bez ROM-u. VIA wybiera zbocze, a emulator emituje krótki impuls w chwili tyku; czas trwania/polaryzacja elektryczna 1SEC nie są modelowane.

**[ZE ŹRÓDEŁ]** [Macintosh 128K/512K Technical Information](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/macintosh/Mac%20Hardware%20Info%20-%20Mac%20128K.pdf#page=31) podaje przerwanie CA2 raz na sekundę; [Macintosh Hardware Memory Map](https://mirrors.apple2.org.za/www.bitsavers.org/pdf/apple/mac/prototypes/1983_Twiggy/Macintosh_Hardware_Memory_Map_19830413.pdf#page=16) wiąże CA2 z `1 SEC CLKOUT` i IFR bit 0.

## M2. Zegar i PRAM

Port B VIA: PB0 dane, PB1 zegar, PB2 włączenie (aktywne zero). Transakcja rozpoczyna się przy PB2=0;
ustawienie PB2=1 ją przerywa. Bajty idą MSB-first. Host ustawia dane przy zegarze niskim i podnosi zegar;
przy odczycie po komendzie PB0 staje się wejściem, pierwszy bit jest próbkowany przy zegarze niskim,
a kolejne bity po cyklu wysokim/niskim.

Bit 7 komendy wybiera odczyt (1) lub zapis (0), bity 1–0 są zawsze `$01`. Dekodowanie nie jest jednolitym
polem bitów 6–2: sekundy używają `$01/$05/$09/$0D` (odczyt `$81/$85/$89/$8D`), gdzie kolejne komendy
wybierają bajty sekund od najmłodszego do najstarszego; PRAM `$00–$0F` używa wzorca `z1aaaa01`, a $10–$13 PRAM (komendy `$21/$25/$29/$2D`) używają wzorca `z010aa01`. `$31` to rejestr testowy (zapis), `$35` rejestr ochrony zapisu (zapis). Dla RTC 343-0042-B komenda rozszerzona spełnia `(cmd & $78) == $38`; następujący bajt koduje adres jako `((cmd & 7) << 5) | ((addr & $7C) >> 2)`, co daje dostęp do PRAM 0–255. Dla RTC 343-0040 bit 7 danych zapisu do `$35` blokuje zapis; typowa sekwencja to `$35` + `$55` (odblokuj), zapisy danych,
następnie `$35` + `$D5` (zablokuj). Zegar to 32-bitowe sekundy od 1904-01-01, little-endian; zapisuj bajty
od najmłodszego. 128K/512K mają 20 bajtów PRAM, Plus ma 256. Źródła: [Apple Technical Information](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/macintosh/Mac%20Hardware%20Info%20-%20Mac%20128K.pdf#page=29), [RTC 343-0042-B](https://github.com/mamedev/mame/blob/master/src/mame/apple/macrtc.cpp), [epoch w dokumentacji Apple](https://developer.apple.com/library/archive/documentation/mac/OSUtilities/OSUtilities-28.html).
- [x] Testy przez rejestry VIA: bity MSB-first, oba wzorce PRAM, extended PRAM Plus, sekundy, write-protect, tick CA2, snapshot i zachowanie PRAM/czasu po resecie.

## M3. SCC i mysz (wymaga S3)

Odczyt od `$9FFFF8` (tylko parzyste): +0 sterowanie B, +2 sterowanie A, +4 dane B, +6 dane A. Zapis od `$BFFFF9`
(tylko nieparzyste), ta sama kolejność. Mysz: ruch X = przerwanie DCD kanału A, kierunek na PB4; ruch Y = DCD kanału B,
kierunek na PB5; przycisk PB3 (0 = wciśnięty).

- [x] Bazowa ścieżka SCC: rejestry kanałów A/B mają źródłowo potwierdzone adresy i lane; testy bez ROM-u sprawdzają
  odczyt/zapis, autowektor IPL2 oraz reset i snapshot.
- [x] SCC kanał A (modem) podłączony do wspólnego `SerialPortViewModel`/panelu. Test bez ROM-u pokrywa TX/RX i
  zatrzymanie odbioru przy pełnym rejestrze danych SCC. Transport jest bajtowy; SCC ma FIFO, tryby przerwań i nadawanie taktowane generatorem (2026-12-11); sync/SDLC, CRC, przerwa i odbiór taktowany baud pozostają otwarte.
- [x] Mysz: SCC DCD A/B i VIA PB4/PB5 podają źródłowo potwierdzone kwadratury; PB3 jest aktywnym nisko przyciskiem.
  Testy bez ROM-u pokrywają cztery kierunki, zbocza/poziomy, IRQ, stan przycisku i snapshot. Ruch hosta jest dawkowany
  jednym zboczem na 8 000 cykli CPU (jawny HLE limit, nie timing z Apple); `IHostMouseSink` jest podpięty do ekranu.
- [x] Odbiór myszy przez ROM/System: ROM Plus v3 + System 4.1 — jedno zbocze DCD = jeden piksel, X+ w prawo, Y+ w dół, kliknięcie i podwójne kliknięcie działają. Potrzebna była poprawka RR2 kanału B SCC (wektor przerwania).

**[ZE ŹRÓDEŁ]** [Apple Macintosh 128K/512K Technical Information, pp.17–19](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/macintosh/Mac%20Hardware%20Info%20-%20Mac%20128K.pdf#page=18) opisuje polaryzację PB3, połączenia X1/Y1 i X2/Y2 oraz zależność fazy od zbocza. [MAME `mac128.cpp`](https://github.com/mamedev/mame/blob/master/src/mame/apple/mac128.cpp) jest źródłem wtórnym dla przykładowego przełączania DCD i kwadratury.

## M4. Klawiatura

Przez rejestr przesuwny VIA, zegar daje klawiatura (CB1), dane na CB2. Komendy: `$10` Inquiry, `$14` Instant,
`$16` Model, `$36` Test. Odpowiedzi: `$7B` nic, `$7D` test w porządku, `$77` błąd. Model M0110 odpowiada `$09`, a
M0110A `$0B` (wartości z wtórnego źródła TMK). Kod klawisza: bit 7 = puszczenie.
8-bitowe transmisje są MSB-first; CB1 taktowane jest przez klawiaturę, a CB2 to dwukierunkowa linia danych. Inquiry bez
zmiany klawisza odpowiada po około 250 ms. HLE utrzymuje okres bitu, ale nie modeluje szerokości impulsu ani setup/hold danych.
Źródła: [specyfikacja klawiatury Apple, §5.1–5.8](https://mirrors.apple2.org.za/www.bitsavers.org/pdf/apple/mac/prototypes/1983_Twiggy/Macintosh_Keyboard_Specification_Nov83.pdf#page=4),
[Guide to Macintosh Family Hardware, rozdz. 7](https://vintageapple.org/inside_o/pdf/Guide_to_Macintosh_Family_Hardware_2nd_Edition_1990.pdf#page=321).
[TMK: Apple M0110 Keyboard Protocol](https://github.com/tmk/tmk_keyboard/wiki/Apple-M0110-Keyboard-Protocol).

- [x] HLE CB1/CB2 i SR: Inquiry z klawiszem i bez, Instant, Model, Test; kolejka przejść down/up, testy bez ROM-u przez magistralę VIA. Migawka odtwarza trwającą transakcję i linie CB1/CB2.
- [x] `send_text` przekazuje wspierane znaki ASCII do kolejki HLE; test adaptera sesji i mapowania klawiszy.
- [x] Interpretacja surowego SR przez firmware (2026-12-11): wcześniejsze założenie, że VIA przy wejściu przesuwa bity w prawo, było błędne. Prawdziwy 6522 przesuwa w lewo i wsuwa CB2 na bit 0 (VICE `viacore.c`, MAME `6522via.cpp`, dane z VIC-20 w `via_sr`), więc odpowiedź klawiatury nadana najstarszym bitem naprzód leży w SR bez odwracania. Poprawione w `Via6522` i w testach Macintosha.
- [ ] Dodać szerokości impulsów i czas setup/hold CB2 (obecnie modelowane są okresy zboczy).
- [ ] Odbiór klawiatury w systemie gościa; wymaga lokalnego ROM-u. Nie potwierdzono poprawności uruchamiania System 6/7.

## M5. Dźwięk do głośników

Próbki już powstają (`MacVideoAudio`, 22254 Hz). Podłącz do odtwarzacza i WAV; dołóż skalę głośności z VIA PA0–PA2
**[ZE ŹRÓDŁA]** (wcześniejszy plan celowo tego nie robił, więc najpierw potwierdzenie).

- [x] Testy: PB7 wycisza; głośność skaluje; WAV ma 22 254 Hz.
- [x] Host WinMM mono korzysta z istniejącego strumienia, ustawień urządzenia/głośności/mute i WAV 16-bit mono PCM. Testy bez ROM-u sprawdzają próbki przez sesję oraz nagłówek i dane WAV 22 254 Hz.
- [x] Testy bez ROM-u potwierdzają wybór strony PA3, wyciszenie PB7 i zakres głośności PA0–PA2. Symulacja 3-bitowego analogowego tłumienia jest liniowym przybliżeniem; źródło nie podaje krzywej wzmacniacza.
- [x] Akceptacja dźwięku z ROM-em (2026-12-11): Plus gra jeden gong (ok. 600 Hz, ok. 45 klatek), potem PB7 wycisza; po resecie PB7 jest podciągnięty (dźwięk wyłączony). Testy `MacRomAcceptanceTests`. Wysokość tonu nie porównana ze sprzętem; 370 próbek na klatkę hosta 1/60 s daje ok. 0,25% błędu względem 60,15 Hz. Nie sprawdzano dźwięku Systemu (Sound cdev, beep).
- [x] RTC i PRAM z ROM-em (2026-12-11): bit danych przyjmowany na zboczu narastającym, drugi zestaw rejestrów sekund; martwa bateria = domyślny PRAM i rok 1904, bateria wpięta = czas hosta (testy `MacRomAcceptanceTests`). PRAM nie jest zapisywany między uruchomieniami.
- [x] Mysz hosta (2026-12-11): wskaźnik Maca podąża za kursorem Windows pętlą zamkniętą (`MacPointerServo.Follow`), bez ucieczki na starcie; sprawdzone w aplikacji z Systemem 4.1.
- [x] Drugi napęd i pusta dyskietka (2026-12-11): `driveIndex` 1, zero-bajtowy obraz jest niesformatowany; brak trybu synchronicznego IWM. Sprawdzone w aplikacji: rozruch tylko z napędu zewnętrznego i „Initialize” pustego 800K (80 ścieżek × 2 strony, weryfikacja, nazwa, montaż, zapis `disk_save`: HFS `BD`, 1594 bloki). Błąd −79 (spdAdjErr) na ścieżce 16 wynikał z ignorowania PWM przez napęd 800K; Plus stroi 800K tak samo jak 400K.

Źródło: [Apple Macintosh 128K/512K Technical Information, pp.9–11](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/macintosh/Mac%20Hardware%20Info%20-%20Mac%20128K.pdf#page=9) opisuje 370 słów na klatkę 60,15 Hz (~22,25 kHz), PA0–PA2 jako ośmiostopniową regulację poziomu, PA3 jako wybór strony i PB7 jako włączenie/wyłączenie toru.

## M6. IWM i stacja dyskietek

**Pliki:** nowe `MacIwm.cs`, `MacSonyDrive.cs`, `MacDiskImage.cs`; moduł i MCP `emulator_media`.

Linie stanu IWM pod `$DFE1FF + n*$200`, n = 0..15: CA0 wył./wł., CA1, CA2, LSTRB, ENABLE, wybór napędu, Q6, Q7.
Wybór rejestru napędu także linią SEL (VIA PA5). Dysk 400K/800K: 80 ścieżek, pięć stref po 16 ścieżek z 12, 11, 10, 9,
8 sektorami po 512 + 12 bajtów znaczników, kodowanie GCR. Formaty: surowy `.dsk`/`.img` (409600, 819200) i DiskCopy
4.2 `.dc42` (nagłówek 84 bajty: nazwa 64, długość danych `$40`, długość znaczników `$44`, sumy `$48` i `$4C`, format
`$50`/`$51`, `$0100` pod `$52`; suma: dodaj słowo big-endian i obróć wynik o 1 w prawo).

- [x] **[ZE ŹRÓDŁA]** (2026-12-11) tabela GCR 6-and-2, pola adresu i danych sektora z sumą kontrolną (`MacGcr.cs`) oraz obraz `.dsk`/`.img`/`.dc42` z sumami DC42 (`MacDiskImage.cs`). Źródło wtórne: [MAME `flopimg.cpp`](https://github.com/mamedev/mame/blob/master/src/lib/formats/flopimg.cpp) i [`ap_dsk35.cpp`](https://github.com/mamedev/mame/blob/master/src/lib/formats/ap_dsk35.cpp), bez pomiaru na napędzie.
- [x] `MacIwm.cs` (2026-12-11): 16 linii stanu pod `$DFE1FF + n*$200` (tylko adresy nieparzyste), rejestr trybu, status (bit 7 sense, bit 5 enable, bity 4-0 tryb), uchwyt zapisu `$BF`, opóźnienie wyłączenia 8 388 608 cykli bez bitu 2 trybu; migawka. Źródło wtórne: MAME `iwm.cpp`. Bez napędu `Sense` = 1. Test z lokalnym ROM-em Plus (v3, `roms/macintosh/mac-plus.rom`): pętla `btst #5` pod `$40010C` jest przekroczona.
- [x] Napęd i odczyt (2026-12-11): `MacSonyDrive.cs` (komendy kroku, kierunku, silnika i wysuwu na LSTRB, linie sense wg CA0-CA2 + SEL, prędkość 400K z PWM `MacDiskSpeed.cs`), `MacTrack.cs` (strumień bitów ścieżki: strefy, przeplot 2:1, sync, 6208 bitów na sektor) i odczyt asynchroniczny w `MacIwm.cs` (komórka 2 µs, bajt gotowy po ustawieniu bitu 7, zerowany 14 taktów po odczycie). Źródło wtórne: MAME `floppy.cpp`, `iwm.cpp`, `mac128.cpp`. Testy `MacSonyDriveTests`: komendy, sense, ścieżka dekoduje się z powrotem, odczyt przez IWM, rozruch bloku `LK` z syntetycznej dyskietki na trzech lokalnych ROM-ach (128K, 512K, Plus v3). Tachometr 60 okresów na obrót (inaczej ROM dzieli przez zero przy kalibracji).
- [x] Obraz w maszynie: `MacintoshEmulatorSession` (`InsertDisk`/`EjectDisk`, `IMediaHolder`, `MediaLocks.Claim` (zapisywalny albo tylko do odczytu zależnie od atrybutu pliku), dysk wraca po resecie i zmianie profilu, wysuw z ROM-u czyści ścieżkę), panel „Stacja dyskietek”, `emulator_media` przez `IEmulatorRuntimeController`, status `MountedDiskPath`.
- [x] Zapis IWM na dysk (2026-12-11): stan zapisu i uchwyt zapisu w `MacIwm` (tryb asynchroniczny, underrun), `MacSonyDrive.WriteBit`, `MacTrack.Decode` (ścieżka z powrotem do obrazu), `MacDiskImage.SetSector`/`ToFileBytes` (raw i DC42 z sumami), sesja: plik zapisywalny jest zajmowany do zapisu, `MediaFileVersion` + `.conflict-*`, `disk_save` (`IEmulatorDiskDrives`), przycisk Zapisz. Źródło wtórne: MAME `iwm.cpp`; bez pomiaru na sprzęcie i System 4.1 sam zapisał na dysk podczas startu (flaga `unsavedChanges`). Otwarte: tryb synchroniczny IWM, zapis w czasie poniżej komórki, zmiany obrazu w stanie zapisanym.
- [ ] Synchroniczny tryb IWM i okna czasowe (mode bity 1, 3, 4) są traktowane jak asynchroniczne 2 µs; nie sprawdzono z prawdziwym Systemem.
- [x] Czarny ekran Plusa (2026-12-11): przyczyną był odwrócony wybór bufora w `RefreshFrame`. PA6 = 1 to bufor ekranu główny, PA3 = 1 to główny bufor dźwięku ([MAME `mac128.cpp`](https://github.com/mamedev/mame/blob/master/src/mame/apple/mac128.cpp): `m_screen_buffer = BIT(data, 6)`, `m_main_buffer = BIT(data, 3)`); kod brał PA6 = 1 za bufor alternatywny i rysował pusty bufor. Poprawione wraz z testem strony audio, który utrwalał błąd. Plus (v3) bez dyskietki dochodzi do szarego pulpitu i ikony dyskietki; test `Plus_rom_shows_a_desktop_pattern_not_a_black_screen_after_boot`. Nie sprawdzono jeszcze, czy ikona miga („?”), ani innych wersji ROM Plus (v1, v2).
- [x] Pętla `$40016C` w 128K/512K (2026-12-11): to procedura „Sad Mac” ROM-u (rysuje kod błędu z `d0` i zapętla się). Test RAM ROM-u (`$400694`) używa bazy `a3 = $600000`, a magistrala nie miała tam RAM: odczyt dawał `$FF`. Źródło: [MAME `mac128.cpp`](https://github.com/mamedev/mame/blob/master/src/mame/apple/mac128.cpp), mapa 128K/512K ma `0x600000-0x6fffff` jako lustro RAM niezależne od overlay (`offset & m_ram_mask`); mapa Plus go nie ma (SCSI od `$580000`). `MacintoshBus` mapuje to lustro tylko przy ROM 64 KB. Po poprawce oba ROM-y wyłączają overlay i pokazują szary pulpit z ikoną dyskietki (PC w pętli `$400532`, czeka na dyskietkę); testy `Original_roms_pass_the_startup_tests…` i `Original_mac_mirrors_ram_at_600000…`. Nie sprawdzono sumy kontrolnej ROM osobno: test sumy `$40067A` przechodzi, bo ROM nie trafia do Sad Mac.
- [x] Testy (`MacDiskImageTests`): sektor w obie strony, strefy 12-8 i 800 sektorów, suma DC42 (dane i znaczniki bez pierwszych 12 bajtów), zła suma lub zły rozmiar/kodowanie = `InvalidDataException` z komunikatem.
- [x] Ochrona plików: plik zapisywalny jest zajmowany do zapisu (jedna maszyna), plik tylko do odczytu może być w kilku (patrz wyżej).

**Odbiór:** ekran z dyskietką („?”) jest (bez dysku). Start z obrazu Systemu: ROM-y są lokalnie, System Tools 2.0 (System 4.1, Finder 5.5, 800K, z archive.org, poza repozytorium) startuje na Plusie do pulpitu Findera z działającą myszą (2026-12-11, sprawdzone przez MCP: kliknięcie „Finder”, podwójne kliknięcie ikony dysku otwiera okno). Nie sprawdzono Systemu 6/7 (obraz Sys6SFD nie ma bloków rozruchowych) ani profili 128K/512K z Systemem.

## M7. Mac Plus: SCSI i 4 MiB (po M6)

NCR 5380 od `$580000`, rejestr co `$10`, zapis pod adresem nieparzystym. **[ZE ŹRÓDŁA]** fazy magistrali. Polecenia:
test unit ready, inquiry, read(6), write(6), read capacity; obraz `.hda`.

- [ ] Testy faz i sektorów; profil 4 MiB; ochrona pliku.
