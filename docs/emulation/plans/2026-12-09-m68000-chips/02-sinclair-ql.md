# Sinclair QL (`sinclairql`)

## Stan

plan. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md). Opis: [sinclair-ql.md](../../sinclair-ql.md).

Projekt: `src/Emulation/WpfApp4.Emu.Machines.SinclairQl`. ROM `roms/sinclairql/ql_js.rom` jest lokalnie. Źródła:
Sinclair QL Software Developer's Guide i QDOS/SMS Reference Manual (linki w opisie maszyny).

Ślad ROM-u JS potwierdza komunikację IPC i obsługę przerwania ramki w QDOS.

## Q1. Protokół IPC zgodny z QDOS

QDOS wysyła jeden bit na zapis do `$18003` i odczytuje odpowiedź z `$18020`. Długości komend i odpowiedzi oraz
źródła są w [opisie IPC](../../sinclair-ql.md#ipc-i-rtc).

**Pliki** `QlIpcHle.cs`, `Zx8302Peripheral.cs`, testy `QlHardwareTests.cs` i `SinclairQlRomTests.cs`.

- [x] Ślad startu ROM-u JS (test pomijany bez pliku). Zapisy do `$18003` to `01 0E 0E 0C 0E 0C 0C 0C 0E`.
  Po inicjalizacji rejestru ROM wysyła komendę `$D` i parametr `1`. Pierwszy odczyt sprawdza zajętość, drugi
  odbiera ten sam bit.
- [x] Tabela komend i źródła w dokumentacji IPC.
- [x] Testy poleceń 1, 8 i 9 bit po bicie oraz odtwarzanie stanu w połowie wymiany.
- [x] Oryginalna procedura IPC ROM-u JS odczytuje status kolejki i rekord sprzętowy F1 `$39`. Cyfra `9` ma kod IPC
  `$10`. Rekordy 8049 i znaki zwracane przez QDOS opisano w [opisie IPC](../../sinclair-ql.md#ipc-i-rtc).
- [x] ROM JS: matryca KEYROW F1 (`row 0`, `bit 1`) generuje rekord IPC `$39`, który QDOS pobiera w zwykłym cyklu.

**Odbiór otwarty.** Testy komendy 8 sprawdzają flagę przytrzymania, modyfikatory, raport utraty danych po
zapełnieniu bufora i przywrócenie migawki po odczycie części rekordu. Osobny odbiór startu i wejścia znaków
w aplikacji wymaga próby na ROM-ach JS i Minerva w trybie realtime.

## Q2. Przerwania ZX8302

Źródła zgłaszają poziom 2. Żądanie zostaje w rejestrze do zapisu jedynki do odpowiadającego mu bitu 0–4.
Zapisane bity 5–7 włączają odpowiednio żądania bitów 0–2. Szczegóły w [opisie przerwań ZX8302](../../sinclair-ql.md#przerwania-zx8302).

**Pliki:** `Zx8302Peripheral.cs`.

- [x] Znaczenie bitów 0–7 przy zapisie i odczycie w dokumentacji.
- [x] Testy zatrzasku podczas potwierdzenia CPU, kasowania wybranych bitów i włączania źródeł.
- [x] Test z ROM-em z Q1 potwierdza obsługę kolejnych przerwań ramki i odbiór F1 z kolejki.
- [ ] Sprawdzenie migania kursora w aplikacji wraz z odbiorem klawiatury po Q5.

## Q3. Microdrive

**Pliki:** `Zx8302Peripheral.cs`, `QlMicrodriveImage.cs`, `QlMicrodriveTests.cs`.

**Fakty ze źródeł:** QLAY to 255 sektorów po 686 bajtów (174930). Sektor: preambuła nagłówka 12 B, znacznik i numer,
nazwa 10 B, losowa wartość i suma; preambuła nagłówka bloku 12 B, numer pliku i bloku oraz suma; preambuła danych 8 B,
512 B danych, suma i 120 B przerwy `$5A`. Suma 16-bitowa startuje od `$0F0F`, dodaje bajty modulo 65536 i jest zapisana
low-byte first. `$18020` bity 0/1 to dane i takt wyboru w łańcuchu, bity 2/3 zapis/kasowanie; QDOS wybiera napęd przez
szeregowe taktowanie jedynki, a potem zer (MDV2: `1,0`), nie przez bezpośredni numer napędu. `$18022` i `$18023` są
osobnymi rejestrami ścieżek 1/2.

- [x] **[ZE ŹRÓDEŁ]** układ QLAY i sumy: [QLAY image format](https://sinclairql.net/djw/docs/formats/MDV%20image%20file%20formats.pdf#page=5);
  wybór napędu i rejestry: [QL Technical Guide, §10.8 i §18.13](https://sinclairql.speccy.org/archivo/docs/sys/QL_Technical_Guide.pdf#page=63).
- [x] Testy jednostkowe: wybór napędu przez łańcuch; przerwa na granicy sektora; odczyt z obu rejestrów i zapis;
  surowy obraz z niepoprawną sumą pozostaje niezmieniony przy ochronie zapisu.
- [x] Testy modułu QL przechodzą; ścieżki insert/eject i ochrona nośnika są pokryte testami modułu.
- [ ] Test z ROM-em i obrazem zbudowanym w teście: `DIR mdv1_` pokazuje nazwę nośnika (wymaga Q5 mapowania
  klawiatury hosta).
- [x] Test sesji: po zewnętrznej zmianie obrazu zapis tworzy `.conflict-*`, a oryginalny plik pozostaje bez zmian.

**Odbiór:** `emulator_media microdrive_new`, potem `FORMAT`, `SAVE`, `DIR` w SuperBASIC, wysunięcie i ponowne włożenie.

## Q4. Dźwięk IPC

**Pliki:** nowy `QlSound.cs`, `QlIpcHle.cs`, maszyna, moduł.

Komenda `$A` uruchamia dźwięk, `$B` go zatrzymuje. Parametry `$A`: `pitch1`, `pitch2`, 16-bitowy interwał,
16-bitowy czas, 4-bitowy krok + 4-bitowy wrap, 4-bitowy random + 4-bitowy fuzz. Czas jest liczony po 72 µs;
zero oznacza dźwięk ciągły. **[ZE ŹRÓDŁA]** dokładny dzielnik częstotliwości nie wynika z dokumentacji komend;
przybliżony wzór `9600/(pitch+1)` wykorzystuje empiryczny punkt z innego emulatora (pitch 50 ≈ 189 Hz).

- [x] Format parametrów i czas 72 µs potwierdzone w QL Technical Guide i QDOS/SMS Reference Manual.
- [x] Testy bez ROM-u: częstotliwość pitch 50 w tolerancji, czas trwania, komenda 11 wycisza, migawka i dekodowanie IPC.
- [x] `IStereoAudioStreamSource`, wyjście WinMM z ustawieniami, nagranie WAV stereo.
- [ ] Odbiór ROM/runtime: `BEEP 20000,10` słychać na wybranym urządzeniu, próbki widoczne w WAV.
- [ ] Zgodność 8049: sweep drugiego pitch, wrap, losowość, fuzz i oryginalny kształt fali.

**Odbiór:** `BEEP 20000,10` w SuperBASIC słychać i widać w WAV.

## Q5. Klawiatura i joysticki

Pełna matryca 8×8 (kursory, Shift, Ctrl, Alt, F1–F5, znaki przestankowe) oraz porty CTL1/CTL2, które w QL są wpięte w
matrycę klawiatury. **[ZE ŹRÓDŁA]** tabela matrycy.

- [x] **[ZE ŹRÓDEŁ]** tabela 8×8 i modyfikatory: [QL New User Guide, rozdział 5](https://sinclairql.speccy.org/djw/mags/qluserworld/QL%20New%20User%20Guide.pdf#page=70); CTL1/CTL2: [QL User Guide, joystick](https://sinclairql.speccy.org/archivo/docs/sys/QL_UsersGuide.pdf#page=218).
- [x] Test mapowania klawiszy, równoczesnych styków i joysticków; IPC command 9 odczytuje połączoną matrycę. Testy core i modułu przechodzą.
- [x] Test modułu: F1 ustawia fizyczny styk i zapisuje kod IPC `$39` tylko raz na keydown. Tekstowe `9` daje
  kod `$10`. Testy obejmują zwolnienie styków po utracie fokusu, akord z Shift, sekwencję od `TypeText` oraz
  wznowienie wpisywania po odtworzeniu migawki.
- [x] `FirmwareStatus` odświeża się po zmianie profilu; test przejścia z ROM-u JS do profilu bez dostępnego ROM-u.
- [x] Release/MCP runtime na lokalnej Minervie, po automatycznym starcie w realtime: `TypeText("PRINT 2+2\r")`
  wyświetla wynik `4`. Host F1 wysłano też do sfokusowanego ekranu podczas menu startowego; Minerva używa F1/F2
  do wyboru trybu monitora/TV, nie do wejścia do SuperBASIC.
- [ ] Osobny odczyt fizycznego F1 przez `INKEY$` (`$E8`) w runtime pozostaje niepotwierdzony; warstwy matrycy,
  rekord IPC `$39` i odbiór rekordu przez ROM JS są sprawdzone testem.

## Q6. Porty SER1 i SER2

ZX8302: `$18002` PC_TCTRL (baud bits 0–2, channel bit 3, serial/MDV-network mode bit 4), `$18020`
PC_MCTRL/PC_IPCRD and `$18022` PC_TDATA. IPC command table: 2/3 open, 4/5 close, 6/7 read SER1/SER2,
13 baud. The host panel is shared via `IEmulatorSerialHost`/`SerialPortViewModel`. The Service Manual describes
11-bit asynchronous RX, up to ~20 buffered bytes per channel, and the IPC-to-ZX8302 P27 link.

- [x] Audit shared serial contract and hardware sources; Amiga A2 is not a dependency.
- [x] Integrate the shared panel and serial endpoint into the QL session/ViewModel; model separate bounded RX queues,
  TX baud codes and 11-bit transmit timing; carry queues and in-flight TX through snapshots.
- [x] Core/module tests: two IPC channels, bounded RX buffers and snapshots, eight TX baud codes and IPC bit framing (39 core / 75 module tests pass).
- [x] ROM/runtime (2026-12-09, JS/MG ROM, loopback): `OPEN #3,ser1`, `PRINT #3,"HI"`, `INPUT #3,a$`, `PRINT #3,a$;"!"`
  gives `HI\nHI!\n` on the cable (`QlSerialRomTests`, skipped without the local ROM). It first failed because the status
  never set bit 4/5 and RDS1/RDS2 answered with a bare data byte. The QDOS driver (`$F4C`-`$102A`) instead tests status
  bit 4 (SER1) / bit 5 (SER2), sends command 6/7 and reads a byte (bits 7-5 error flags, bits 4-0 byte count) followed by
  that many data bytes in one transfer, three at a time while three or more remain.
- [x] RDS1/RDS2 framing taken from the ROM driver, not from the 8049 listing (downloads were blocked). Open: SER2 live,
  the meaning of the three flag bits (always 0 here), and a check against the real 8049 listing.
Poza zakresem: QNET, Gold Card, 8-bitowa szyna 68008 i spowalnianie przez ZX8301 (opisane jako ograniczenie).
