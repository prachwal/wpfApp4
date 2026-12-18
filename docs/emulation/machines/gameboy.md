# Nintendo Game Boy / Game Boy Color

**ID:** gameboy  
**Moduł:** WpfApp4.Modules.GameBoy  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Sharp LR35902 (4.19 / 8.39 MHz) |
| Wideo | DMG/CGB PPU/LCD 160x144 |
| Audio | DMG/CGB APU, 4 channels |
| Modele / profile | dmg, cgb |
| Formaty nośników | .gb, .gbc |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Sharp LR35902 (4.19 / 8.39 MHz)
- [x] Wideo: DMG/CGB PPU/LCD 160x144
- [x] Audio: DMG/CGB APU, 4 channels
- [x] Modele/profile wymienione w inwentarzu: dmg, cgb
- [x] Nośniki wymienione w inwentarzu: .gb, .gbc

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

Roadmapa odnotowuje częściowe odwzorowanie timingów CPU/PPU. PPU pobiera numer kafelka i oba bajty danych w osobnych fazach. Dane obiektów są zatrzaskiwane podczas postoju transferu. Tryb CGB obejmuje banki VRAM/WRAM, palety RGB555, atrybuty kafelków, GDMA/HDMA oraz podwójną prędkość CPU (`KEY1` + `STOP`). Szczegóły: [dokumentacja Game Boy](../game-boy.md).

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
- [x] Regulacja kolorów CRT — gotowe
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe

### Czasowanie PPU

Skan OAM sprawdza kolejne wpisy co dwa doty. Test obejmuje zmianę OAM przez DMA w trakcie skanowania oraz odtworzenie migawki w połowie trybu 2. Czas odczytu poszczególnych bajtów OAM pozostaje przybliżony.

Zapis STAT na DMG na jeden cykl maszynowy uaktywnia wszystkie źródła przerwania. Model zachowuje stan impulsu w zapisie maszyny. CGB nie generuje tego impulsu. Opis zachowania zawiera [Pan Docs](https://eldred.fr/pandocs/STAT.html).

Porównania obrazów Mealybug nadal wykazują różnice przy zmianach SCY, palet i okna. Przesunięcie żądania STAT o cztery dodatkowe doty poprawiało część obrazów, ale naruszało test czasu przerwania, więc zostało odrzucone.

Po wyłączeniu okna wybór kafelka tła pomija dolne trzy bity SCX. Test obejmuje wszystkie osiem wartości tego przesunięcia. Porównanie 22 dodatkowych obrazów DMG z Mealybug nie wykazało zgodności pikselowej. Cztery dotychczasowe testy obejmują dwa obrazy DMG oraz przełączanie okna na CGB C i D. Lokalny katalog ROM-ów można wskazać przez `WPFAPP_MEALYBUG_DIR`.

Referencje CGB dla części testów WX zawierają komunikat o braku wyniku. Takie obrazy nie służą do oceny zgodności pikselowej.

[Skrypt diagnostyczny Mealybug](../../../tools/diagnostics/mealybug-compare.py) uruchamia lokalne ROM-y do `LD B,B` i porównuje klatki z plikami PNG. Uruchom `python tools/diagnostics/mealybug-compare.py` po zainstalowaniu Pillow i .NET 10. Opcja `--roms` wskazuje katalog z ROM-ami i PNG. Skrypt zwraca kod 1 przy różnicach lub niedostępnych porównaniach. Dla CGB normalizuje kolory tła i obiektów do odcieni palety zgodności DMG. Rewizja DMG-B nie jest modelowana osobno.

W lokalnym zestawie 32 z 71 porównywanych obrazów było zgodnych, a 2 obrazy DMG-B pominięto. Obrazy referencyjne pochodzą z emulatora autora. Repozytorium zawiera również zdjęcia rzeczywistych urządzeń.

Opcja `--details` wypisuje współrzędne i kolory pierwszych ośmiu różniących się pikseli każdego obrazu.

CPU odczytuje magistralę na początku cyklu M i rozlicza pozostały czas przed kolejnym dostępem. Fazę zapisu palety wyrównano o jeden dot do fazy wyjściowej PPU na podstawie obrazów Mealybug. Impuls OAM STAT linii 0 występuje cztery doty po zawinięciu ramki. Próby `m3_bgp_change`, `m3_bgp_change_sprites` i `m3_obp0_change` są zgodne pikselowo na DMG i CGB C/D.

Przy WX=0 PPU pobiera bieżące dolne bity SCX w chwili aktywacji okna. Niezerowy SCX wydłuża restart o jeden dot. `m3_window_timing_wx_0` jest zgodny pikselowo na DMG i CGB C/D. Faza zapisu SCX została wyrównana względem zatrzasku PPU na podstawie prób Mealybug.

Zmiana WX przed odczytem numeru przyciętego kafelka może anulować pobranie okna. Po odczycie kafelek pozostaje w kolejce. Próby `m3_window_timing` są zgodne na DMG i CGB C/D, a `m3_wx_4_change` i `m3_wx_5_change` na DMG.

Rozmiar obiektu z LCDC jest próbkowany przy odczycie każdej płaszczyzny. Test obejmuje zmianę rozmiaru pomiędzy odczytami i odtworzenie migawki. W próbie Mealybug `m3_lcdc_obj_size_change_scx` obrazy CGB C i D są zgodne pikselowo.

Warunek WY jest sprawdzany na początku linii także przy wyłączonym oknie, zgodnie z [Pan Docs](https://eldred.fr/pandocs/Window.html). Test obejmuje późniejsze włączenie okna. Impuls OAM STAT przy wejściu w VBlank jest zgłaszany razem z VBlank. Testy Mealybug `m2_win_en_toggle` i `m3_lcdc_win_en_change_multiple` są zgodne pikselowo na DMG i CGB C/D.

Stan po starcie zawiera rozwinięte kafelki logo z nagłówka kartridża i znak ®. PPU próbkuje dolne bity SCX podczas pierwszego widocznego pobrania kafelka. Test `m3_scx_low_3_bits` jest zgodny pikselowo na DMG i CGB C/D.

Obiekty przycięte przy lewej krawędzi są pobierane przed pierwszym widocznym pikselem. Test obejmuje zmianę rozmiaru LCDC po pobraniu oraz odtworzenie migawki. `m3_lcdc_obj_size_change` jest zgodny pikselowo na CGB C/D.

Opadające zbocze `TILE_SEL` podczas odczytu płaszczyzny uwzględnia różnicę CGB-C i CGB-D. Testy obejmują obie płaszczyzny i zapis stanu w trakcie odczytu. Nietypowe konflikty przy włączaniu bitu i w podwójnej prędkości pozostają do sprawdzenia według [notatek Mealybug](https://github.com/mattcurrie/mealybug-tearoom-tests/blob/master/the-comprehensive-game-boy-ppu-documentation.md#tile_sel-bit-4).

DMG próbkuje wybór mapy LCDC przy odczycie numeru kafelka. Próba `m3_lcdc_bg_map_change` jest zgodna pikselowo na DMG. CGB zachowuje wcześniejszy moment wyboru mapy. Pełne porównanie obejmuje 33 zgodne obrazy z 71, a dwie referencje DMG-B wymagają osobnego modelu.


## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [game-boy](../game-boy.md)
