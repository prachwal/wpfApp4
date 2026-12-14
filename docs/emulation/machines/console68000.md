# 68000 Console

**ID:** console68000  
**Moduł:** WpfApp4.Modules.Console68000  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Motorola MC68000 |
| Wideo |  |
| Audio |  |
| Modele / profile | console68000-4mhz, console68000-8mhz, console68000-16mhz |
| Formaty nośników | .bin |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Motorola MC68000
- [x] Wideo: 
- [x] Audio: 
- [x] Modele/profile wymienione w inwentarzu: console68000-4mhz, console68000-8mhz, console68000-16mhz
- [x] Nośniki wymienione w inwentarzu: .bin

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Monitor D/G/M/? działa tylko na stałym zakresie/adresie $001000; brak parsera adresów i zapisu wartości hex.

## Checklista funkcji aplikacji

To kryteria interfejsu i integracji; nie są miarą zgodności sprzętowej.

### Rdzeń i interfejs

- [x] Włączanie/wyłączanie — gotowe
- [x] Start/pauza/stop — gotowe
- [x] Reset — gotowe
- [x] Tryby prędkości — gotowe
- [x] Telemetria FPS i cykli — gotowe
- [x] Wybór profilu/ROM-u — gotowe
- [x] Skanlines i proporcje obrazu — nie dotyczy
- [x] Klawiatura i pasek poleceń — gotowe
- [x] Gamepad/joystick — nie dotyczy
- [x] Audio WinMM i ustawienia — nie dotyczy
- [x] Integracja MCP — gotowe
- [x] Lokalizacja PL/EN — gotowe
- [x] Build bez ostrzeżeń i testy — gotowe

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — nie dotyczy
- [x] Filtr fosforu — nie dotyczy
- [x] Regulacja kolorów CRT — nie dotyczy
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe (rejestry, deasemblacja, pamięć i breakpointy przez wspólny debugger; ograniczenie adresu dotyczy monitora w ROM-ie gościa)

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [console68000](../console68000.md)

