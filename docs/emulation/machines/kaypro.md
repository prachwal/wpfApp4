# Kaypro II / 4

**ID:** kaypro  
**Moduł:** WpfApp4.Modules.Kaypro  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Zilog Z80 (2.5 MHz) |
| Wideo | CRT 80x24 Text Mode |
| Audio | Beeper / Piezo |
| Modele / profile | kaypro2-builtin, kaypro2-rom, kaypro4-rom |
| Formaty nośników | .img, .ima, .dsk, .raw, .bin |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Zilog Z80 (2.5 MHz)
- [x] Wideo: CRT 80x24 Text Mode
- [x] Audio: Beeper / Piezo
- [x] Modele/profile wymienione w inwentarzu: kaypro2-builtin, kaypro2-rom, kaypro4-rom
- [x] Nośniki wymienione w inwentarzu: .img, .ima, .dsk, .raw, .bin

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- RS-232: bajty idą kablem bez ustawień linii (serial_configure nie wpływa na port).
- Drukarka Centronics jest zawsze podłączona: bajty z portu 08h i strobu (bit 4 portu 1Ch; gotowość to bit 3, silnik napędu bit 5, dzwonek bit 6, jak w ROM-ie 81-149C) trafiają do pamięci (limit 4 MiB), a printer_save renderuje je jako Epson FX-80 do stron PNG (zob. printers.md). Wcześniej bez pliku wyjściowego drukarka była stale zajęta. Wydruk można dodatkowo dopisywać do pliku (`printer_file_attach`, przycisk w panelu). Zgodności FX-80 z prawdziwą drukarką nie sprawdzono.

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
- [x] Gamepad/joystick — nie dotyczy
- [x] Audio WinMM i ustawienia — gotowe
- [x] Integracja MCP — gotowe
- [x] Lokalizacja PL/EN — gotowe; tytuł debuggera Z80 zmienia język razem z aplikacją
- [x] Build bez ostrzeżeń i testy — gotowe

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — gotowe
- [x] Filtr fosforu — gotowe
- [x] Regulacja kolorów CRT — gotowe
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe

## Konfiguracja płyty

Presety wybierają płytę Kaypro II lub 4, 64 KiB RAM i zegar 2,5 MHz.
`romSet` wybiera wbudowany rozruch albo lokalny monitor 81-149C (2 KiB) lub 81-232 (4 KiB, Kaypro 4 ’83). 81-146 jest ROM-em generatora znaków. Role i rozmiary monitorów potwierdza [sterownik MAME](https://github.com/mamedev/mame/blob/master/src/mame/kaypro/kaypro.cpp). Rozruch z 81-232 wymaga lokalnego obrazu tego monitora.
Przy braku lokalnego ROM-u sesja używa wbudowanego rozruchu i pokazuje źródło zastępcze.

## Wejście i zapis dyskietek

Kolejka klawiatury i portu szeregowego czeka na miejsce w FIFO SIO. Rzeczywisty przepełniony odbiornik nadal zgłasza overrun. W MCP `set_expansion` z `drive-a-write` lub `drive-b-write` przełącza zapis włożonego obrazu bez resetu.

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)

