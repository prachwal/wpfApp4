# Sinclair QL

**ID:** sinclairql  
**Moduł:** WpfApp4.Modules.SinclairQl  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Cpu68000 (MC68008-compatible instruction core), 7.5 MHz; 8-bit bus timing omitted |
| Wideo | ZX8301 render 512x256, 4/8 colors; sampled from RAM, simplified flash |
| Audio | IPC HLE approximated QL BEEP PCM (mono duplicated to stereo), settings-aware WinMM and stereo WAV; no 8049 sweep/noise fidelity |
| Modele / profile | ql-js, ql-mg, ql-js-640k |
| Formaty nośników | .mdv |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Cpu68000 (MC68008-compatible instruction core), 7.5 MHz; 8-bit bus timing omitted
- [x] Wideo: ZX8301 render 512x256, 4/8 colors; sampled from RAM, simplified flash
- [x] Audio: IPC HLE approximated QL BEEP PCM (mono duplicated to stereo), settings-aware WinMM and stereo WAV; no 8049 sweep/noise fidelity
- [x] Modele/profile wymienione w inwentarzu: ql-js, ql-mg, ql-js-640k
- [x] Nośniki wymienione w inwentarzu: .mdv

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- 68008 8-bit bus/ZX8301 contention nie jest modelowane.
- Wspólny raster renderer działa, ale brak testu PAR/4:3 QL; framebuffer pozostaje 512x256.
- Generator QL BEEP używa przybliżonego dzielnika i kwadratowego PCM; nie emuluje 8049 ani sweep, wrap, random/fuzz.
- Microdrive zachowuje strumień QLAY, wybiera napędy szeregowo i udostępnia osobne ścieżki; nie dekoduje granic bloków, preambuł i sum kontrolnych.
- ROM JS obsługuje przerwania ramki ZX8302 i pobiera rekord F1 z kolejki IPC. Minerva w realtime wykonała `PRINT 2+2` przez TypeText i wyświetliła 4; bezpośredni odczyt F1 przez INKEY$ pozostaje do sprawdzenia.
- HLE 8049 używa styków hosta do KEYROW i kolejki IPC. Sprzętowe opóźnienie skanera i odbijanie styków nie są modelowane.
- CTL1 i CTL2 odwzorowują fizyczne styki KEYROW; elektryczny ghosting nie jest modelowany.
- SER1/SER2 korzystają ze wspólnego panelu i modelowanych kolejek ZX8302; Odbiór IPC (status bity 4/5, RDS1/RDS2: bajt z liczbą i bajty danych) zgodny ze sterownikiem w ROM-ie i sprawdzony na SER1 w działającym ROM-ie (pętla zwrotna, INPUT #3); SER2 bez uruchomienia, flagi błędów w odpowiedzi nie są modelowane, listing 8049 niepotwierdzony.

## Checklista funkcji aplikacji

To kryteria interfejsu i integracji; nie są miarą zgodności sprzętowej.

### Rdzeń i interfejs

- [x] Włączanie/wyłączanie — gotowe
- [x] Start/pauza/stop — gotowe
- [x] Reset — gotowe
- [x] Tryby prędkości — gotowe
- [x] Telemetria FPS i cykli — gotowe
- [x] Wybór profilu/ROM-u — gotowe
- [x] Skanlines i proporcje obrazu — gotowe (wspólny widok ma przełącznik skanlinii i dopasowuje obraz QL do 4:3)
- [x] Klawiatura i pasek poleceń — gotowe
- [x] Gamepad/joystick — gotowe
- [x] Audio WinMM i ustawienia — gotowe
- [x] Integracja MCP — gotowe
- [x] Lokalizacja PL/EN — gotowe
- [x] Build bez ostrzeżeń i testy — gotowe

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — gotowe
- [x] Filtr fosforu — gotowe
- [x] Regulacja kolorów CRT — gotowe
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe (rejestry, pamięć, deasemblacja i breakpointy przez wspólny debugger; limit przestrzeni debugowania wynosi 1 MiB)

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [sinclair-ql](../sinclair-ql.md)

