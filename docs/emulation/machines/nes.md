# Nintendo Entertainment System

**ID:** nes  
**Moduł:** WpfApp4.Modules.Nes  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Ricoh 2A03/2A07, wariant rdzenia MOS 6502 |
| Wideo | NES PPU, 256 × 240, renderowanie po kropce |
| Audio | APU, 5 kanałów, PCM mono 44,1 kHz |
| Modele / profile | nes-ntsc, nes-pal |
| Formaty nośników | .nes |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Ricoh 2A03/2A07, wariant rdzenia MOS 6502
- [x] Wideo: NES PPU, 256 × 240, renderowanie po kropce
- [x] Audio: APU, 5 kanałów, PCM mono 44,1 kHz
- [x] Modele/profile wymienione w inwentarzu: nes-ntsc, nes-pal
- [x] Nośniki wymienione w inwentarzu: .nes

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- MCP udostępnia nes_set_buttons, stan PPU i wspólny debugger. Cztery podglądy PPU zwracają bajty palety, OAM, nametables i pattern tables; ich rozmiary zweryfikowano w runtime.
- Kod zawiera testy jednostkowe i testy ROM. Jawnie pominięte próby, ograniczenia zgodności i odbiór etapu opisuje nes.md.
- Pierwszy pad obsługuje klawiaturę oraz fizyczny kontroler XInput z wybranego slotu; mapowanie NES można ustawić w profilu „NES / Famicom Controller”. MCP steruje oboma portami. Test runtime nie wykrył podłączonego urządzenia XInput.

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
- [x] Klawiatura i pasek poleceń — nie dotyczy
- [x] Gamepad/joystick — gotowe
- [x] Audio WinMM i ustawienia — gotowe
- [x] Integracja MCP — gotowe
- [x] Lokalizacja PL/EN — gotowe
- [x] Build bez ostrzeżeń i testy — potwierdzone dla projektów urządzeń, maszyny i modułu; szczegóły i pominięcia ROM w [raporcie weryfikacji](../nes/nes.md#weryfikacja-rom)

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — gotowe
- [x] Filtr fosforu — gotowe
- [x] Regulacja kolorów CRT — gotowe
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [README](../nes/README.md)

