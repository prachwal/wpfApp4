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
- [x] Oryginalna procedura IPC ROM-u odczytuje status kolejki i kod F1 `$39`. To potwierdza kod odbierany
  przez IPC; warstwa hosta nie może wpisywać bajtu `$39` przez `TypeText`, bo w kolejce znaków oznacza on ASCII `9`.
- [ ] Test z ROM-em: F1 przechodzi do SuperBASIC, wpisane `PRINT 2+2` pokazuje 4 (porównaj obraz).

**Odbiór otwarty.** W bieżącej kompilacji Release przez wbudowany MCP uruchomiono QL z lokalnym ROM-em JS, a następnie
Minerva. Po 5 s przy prędkości bez limitu obraz obu ROM-ów pozostał pusty (czarny z niebieskim pasem), bez ekranu
SuperBASIC. Na Minerva F1 wysłano do sfokusowanego ekranu QL; późniejsze wpisanie `PRINT 2+2` znak po znaku z odstępem
500 ms wywołało powtarzające się komunikaty `bad line` i `syntax error`, bez wyniku `4`. CPU wykonywał kod ROM-u
(PC `$0830` po próbie), ale test nie rozstrzyga jeszcze, czy przyczyną jest niezgodność IPC/klawiatury, renderera,
czy dalsze zachowanie ROM-u. Nie oznaczać startu QDOS jako zaliczonego.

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
- [x] Test modułu: F1 ustawia fizyczny styk matrycy bez dopisywania ASCII `9` do kolejki IPC; keyup zwalnia styk.
- [x] `FirmwareStatus` odświeża się po zmianie profilu; test przejścia z ROM-u JS do profilu bez dostępnego ROM-u.
- [ ] Odbiór ROM/runtime: F1 z hosta przechodzi do SuperBASIC, a wpisanie `PRINT 2+2` daje wynik 4. Próba w Release/MCP
  na Minerva: F1 nie uruchomiło SuperBASIC, a wpisywany tekst wywołał `bad line`/`syntax error`; kryterium niezaliczone.

## Q6. Porty SER1 i SER2

ZX8302: `$18002` PC_TCTRL (baud bits 0–2, channel bit 3, serial/MDV-network mode bit 4), `$18020`
PC_MCTRL/PC_IPCRD and `$18022` PC_TDATA. IPC command table: 2/3 open, 4/5 close, 6/7 read SER1/SER2,
13 baud. The host panel is shared via `IEmulatorSerialHost`/`SerialPortViewModel`. The Service Manual describes
11-bit asynchronous RX, up to ~20 buffered bytes per channel, and the IPC-to-ZX8302 P27 link.

- [x] Audit shared serial contract and hardware sources; Amiga A2 is not a dependency.
- [x] Integrate the shared panel and serial endpoint into the QL session/ViewModel; model separate bounded RX queues,
  TX baud codes and 11-bit transmit timing; carry queues and in-flight TX through snapshots.
- [x] Core/module tests: two IPC channels, bounded RX buffers and snapshots, eight TX baud codes and IPC bit framing (39 core / 75 module tests pass).
- [ ] ROM/runtime: `OPEN #3,ser1` and loopback on a live runtime remain unverified.
- [ ] Verify the exact 8049 RDS1/RDS2 byte/reply framing from the source disassembly. Current HLE returns one 8-bit
  byte per read command, a provisional model choice; it is not confirmed against the 8049 listing. The ZIP is indexed
  at [IPC8049 disassembly](https://sinclairql.net/djw/docs/disassem/index.html), but downloads were blocked in this run.
Poza zakresem: QNET, Gold Card, 8-bitowa szyna 68008 i spowalnianie przez ZX8301 (opisane jako ograniczenie).
