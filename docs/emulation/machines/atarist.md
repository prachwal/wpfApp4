# Atari ST

**ID:** atarist  
**Moduł:** WpfApp4.Modules.AtariSt  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Motorola 68000 @ 8.02 MHz |
| Wideo | Shifter (320x200x16, 640x200x4, 640x400x2) |
| Audio | YM2149 (3-channel PSG) |
| Modele / profile | st-520-pal, st-1040-pal, st-1040-mono |
| Formaty nośników | .st, .msa, .img, .hd |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Wymaga lokalnego TOS/EmuTOS 192 KiB. EmuTOS GEM uruchomiono; oryginalny TOS nie jest zweryfikowany.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Motorola 68000 @ 8.02 MHz
- [x] Wideo: Shifter (320x200x16, 640x200x4, 640x400x2)
- [x] Audio: YM2149 (3-channel PSG)
- [x] Modele/profile wymienione w inwentarzu: st-520-pal, st-1040-pal, st-1040-mono
- [x] Nośniki wymienione w inwentarzu: .st, .msa, .img, .hd

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Atari ST ma command-level ACSI; odbiór startu partycji ACSI przez EmuTOS pozostaje otwarty. USART MFP obsługuje wspólny panel RS-232 i formatowanie znaków; timing ramek i BREAK nie są cycle-exact. Brak host MIDI; Shifter i MFP nie są cycle-exact.
- Boot needs a local 192 KiB image; EmuTOS reaches the GEM desktop, original TOS has not been checked.
- Host maps all tested Atari key scan codes; IKBD parameters, joystick modes, clock and selected mouse commands are covered. Absolute-mouse limits/reporting semantics and ROM runtime acceptance remain open.

## Checklista funkcji aplikacji

To kryteria interfejsu i integracji; nie są miarą zgodności sprzętowej.

### Rdzeń i interfejs

- [x] Włączanie/wyłączanie — gotowe
- [x] Start/pauza/stop — gotowe
- [x] Reset — gotowe
- [x] Tryby prędkości — gotowe
- [x] Telemetria FPS i cykli — gotowe
- [x] Wybór profilu/ROM-u — gotowe
- [x] Skanlines i proporcje obrazu — gotowe
- [x] Klawiatura i pasek poleceń — gotowe (mapowanie klawiszy hosta i wspólne polecenie wysyłania tekstu)
- [x] Gamepad/joystick — gotowe
- [x] Audio WinMM i ustawienia — gotowe
- [x] Integracja MCP — gotowe
- [x] Lokalizacja PL/EN — gotowe
- [x] Build bez ostrzeżeń i testy — build projektu testowego bez ostrzeżeń; testy modułu 14/14

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — gotowe
- [x] Filtr fosforu — gotowe
- [x] Regulacja kolorów CRT — gotowe
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe (rejestry 68000, deasemblacja, pamięć i breakpointy przez wspólny debugger)

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [atari-st](../atari-st.md)

