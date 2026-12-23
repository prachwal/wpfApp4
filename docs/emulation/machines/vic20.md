# Commodore VIC-20

**ID:** vic20  
**Moduł:** WpfApp4.Modules.Vic20  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | MOS 6502 (1,108404 MHz PAL / 1,022727 MHz NTSC) |
| Wideo | VIC-I 6561/6560, obraz 216x240 z ramką |
| Audio | VIC-I: 3 głosy i szum, WinMM 44,1 kHz |
| Modele / profile | pal, ntsc |
| Formaty nośników | .d64, .prg, .tap, .crt, .bin, .a0 |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Płyta `vic20` wybiera zestaw ROM PAL lub NTSC i odpowiadający mu zegar.
Parametr `ramBlocks` opisuje maskę czterech bloków RAM pod adresami
0400h, 2000h, 4000h i A000h. Bloki pozostają dostępne jako rozszerzenia w interfejsie.

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: MOS 6502 (1,108404 MHz PAL / 1,022727 MHz NTSC)
- [x] Wideo: VIC-I 6561/6560, obraz 216x240 z ramką
- [x] Audio: VIC-I: 3 głosy i szum, WinMM 44,1 kHz
- [x] Modele/profile wymienione w inwentarzu: pal, ntsc
- [x] Nośniki wymienione w inwentarzu: .d64, .prg, .tap, .crt, .bin, .a0

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Brak emulacji procesora stacji 1541 (Exact 1541, turbo, zabezpieczenia, G64); stacja 8 działa na poziomie KERNAL-a.
- RS-232 (wirtualny kabel) działa przez KERNAL; po OPEN dwa pierwsze odebrane bajty bywają gubione lub przekłamane (KERNAL, nie porównano ze sprzętem).
- Paddle i pióro świetlne są w rdzeniu, ale bez UI i MCP.
- Stan dyskietki, kasety i klawiatury nie trafia do save state; z włożonym kartridżem zapisu stanu nie ma.
- RS-232: bajty idą kablem bez ustawień linii (baud, format i RTS/CTS z panelu nie docierają do portu): programowy UART na VIA bierze czas bitu z komórek KERNAL-a $0299/$029A.
- Drukarki na magistrali IEC (set_expansion printer-mps801, -mps803, -nl10, -fx80, -fx100 jako urządzenie 4 i printer-1520 jako urządzenie 6; zapis stron PNG przez printer_save, zob. printers.md): sprawdzone testem na prawdziwym KERNAL-u (OPEN4,4 i PRINT#4 dostarczają bajty do drukarki) i w działającej aplikacji (strona PNG z MPS-801).
- Brak IEmulatorDisplayOptions w tym module: regulacje CRT (set_display) niedostepne.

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
- [x] Regulacja kolorów CRT — gotowe (siła efektu CRT, Color Bleed i Saturation w widoku rasterowym)
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe

## Przewijanie taśmy

Przewinięcie podczas nagrywania najpierw utrwala zarejestrowane impulsy, a następnie ustawia pozycję na początku taśmy.

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)

