# Nintendo Game Boy / Game Boy Color

## Zakres

Emulator obejmuje monochromatyczny Game Boy (DMG) i natywny Game Boy Color (CGB), wybierane przez profile `dmg` i `cgb`. Moduł akceptuje ROM-y `.gb` oraz `.gbc`. Super Game Boy pozostaje poza zakresem.

## Układy i projekty

- CPU Sharp LR35902: `src/Emulation/WpfApp4.Emu.Cpu.Lr35902`
- Urządzenia DMG/CGB: `src/Emulation/WpfApp4.Emu.Devices.GameBoy`
- Maszyna i mapa pamięci: `src/Emulation/WpfApp4.Emu.Machines.GameBoy`
- Moduł aplikacji: `src/Modules/WpfApp4.Modules.GameBoy`

Każdy blok ma oddzielny dokument projektowy podlinkowany w [głównym planie Game Boya](plans/2026-12-11-game-boy-plan.md): CPU, PPU/LCD, timer, przerwania, APU, OAM DMA, joypad, serial, magistrala/pamięć i kartridż/MBC.

## Stan i ograniczenia

CPU wykonuje legalne opcode'y bazowe i CB, obsługuje debugger, przerwania, HALT/STOP oraz snapshot. Jedenaście nielegalnych opcode'ów blokuje CPU do resetu. Taktowanie urządzeń odbywa się w trakcie dostępu CPU do magistrali, ale modyfikacje rejestrów są atomowe na instrukcję, nie cykl po cyklu. [Tabela instrukcji SM83](https://fileformats.org/code/program/z80/sm83/).

Boot ROM nie jest wykonywany. Reset ustawia stan, który zostawia boot ROM DMG (Pan Docs, „Power Up Sequence”): rejestry CPU, LCD włączony, `BGP=$FC`, APU włączone, żądanie VBlank i fazę dzielnika `$ABC8` (dobraną do testów `boot_div` i `gbmicrotest`). PPU startuje od linii 0, a nie od dokładnego punktu przekazania sterowania.

OAM DMA zajmuje OAM i tę magistralę, z której czyta (VRAM albo zewnętrzną ROM/RAM). Druga magistrala, rejestry i HRAM pozostają dostępne. Nowe zlecenie DMA jest odroczone o cykl magistrali, a przy restarcie poprzedni transfer działa do chwili przejęcia. Zapisy CPU do OAM sprawdzają blokadę na początku cyklu. Odczyt kolidujący ze źródłem DMA zwraca w emulatorze `$FF`. Sprzęt może zwrócić przesyłany bajt.

PPU generuje tło, okno i obiekty oraz blokuje VRAM/OAM w odpowiednich trybach. Transfer uwzględnia przewijanie SCX, restart okna i postoje pobierania obiektów według [Pan Docs](https://gbdev.io/pandocs/Rendering.html). Numer kafelka i oba bajty danych są pobierane w osobnych fazach. Dane obiektów są zatrzaskiwane podczas postoju transferu, a paleta DMG jest odczytywana przy wyjściu piksela. Snapshot zachowuje stan transferu. APU ma cztery kanały DMG oraz stereo; serial działa bez partnera, więc linia wejściowa pozostaje wysoka. Obsługiwane mappery to ROM-only, MBC1, MBC2, MBC3 z RTC oraz MBC5. Dane baterii są zapisywane przy wysunięciu/zwalnianiu sesji do `.sav` z ochroną przed kolizją pliku.

W CGB zapis SCY jest widoczny dla pobierania danych po dwóch taktach PPU. Opóźnienie obejmuje zachowanie rewizji CGB-D i późniejszych oraz jest zachowywane w migawce. Szczegóły rewizji opisuje [dokumentacja Mealybug](https://github.com/mattcurrie/mealybug-tearoom-tests/blob/master/the-comprehensive-game-boy-ppu-documentation.md).

Tryb CGB obejmuje banki VRAM i WRAM, palety RGB555, atrybuty kafelków, GDMA/HDMA oraz przełączanie podwójnej prędkości CPU przez `KEY1` i `STOP`. Szczegóły pierwotnego zakresu DMG opisują [plany bloków](plans/2026-12-11-game-boy-plan.md#projekty-poszczególnych-bloków-dmg).

Na sprzęcie CGB kartridż z wyzerowanym bitem 7 nagłówka `0143` działa w trybie zgodności DMG. Rejestry BGP i OBP wybierają wtedy kolory z palet CGB, a rejestry trybu kolorowego są niedostępne dla CPU. Przy pominięciu boot ROM-u paleta jest wybierana według nagłówka kartridża. Wybór przyciskami podczas startu pozostaje niezaimplementowany. [Opis sprzętu](https://gbdev.io/pandocs/Power_Up_Sequence.html).

## Sterowanie

Fizyczny pad korzysta z wybranego slotu i martwej strefy w ustawieniach kontrolera. Mapowanie Game Boya używa profilu celu `nes` z ustawień. Domyślnie D-pad/analogowy drążek steruje kierunkami, przyciski A/B pada odpowiadają A/B Game Boya, `Back` odpowiada `Select`, a `Start` odpowiada `Start`; zapisane zmiany mapowania są respektowane. Zachowano osobne stany pada, klawiatury i zdalnego joysticka, więc zwolnienie jednego źródła nie kasuje pozostałych.

MCP-owy `IEmulatorJoystickController` jest ograniczony do kierunków i `fire` (przycisk A); pełne osiem przycisków dotyczy fizycznego pada.

## Zewnętrzne testowe ROM-y

Uruchomiono 2026-12-12 zbiór [c-sp/game-boy-test-roms](https://github.com/c-sp/game-boy-test-roms) v7.0 (ROM-y poza repozytorium), bez interfejsu aplikacji, tylko testy dotyczące DMG.

| Zestaw | Zaliczone |
| --- | --- |
| Blargg | 31 / 44 |
| Mooneye Test Suite | 57 / 95 |
| Mooneye (fork wilbertpol) | 33 / 99 |
| gbmicrotest | 266 / 513 |
| dmg-acid2 | 1 / 1 |
| Mealybug Tearoom, DMG-blob | 2 / 24 identyczne obrazy |
| age-test-roms | 1 / 11 |
| pozostałe (scribbltests, turtle, little-things, bully, strikethrough, mbc3-tester, same-suite) | 6 / 14 |

Główne braki widoczne w wynikach:

- PPU przybliża fazy pobierania danych, anulowanie pobierania obiektów, zmiany WX po starcie okna i szczególne zachowania sprzętu przy zmianach rejestrów w trakcie linii. Pełna zgodność z Mealybug i Mooneye `acceptance/ppu` wymaga dalszej weryfikacji.
- Ponowne porównanie 24 obrazów Mealybug DMG przy instrukcji `LD B,B` dało 42 158 różniących się pikseli wobec 66 455 przed korektami czasowania CPU, STAT i okna. Test WX=6 ma 9 różniących się pikseli, a dwa obrazy są identyczne ze wzorcami. Największe pozostałe różnice dotyczą zmian SCY i wielokrotnego przełączania okna.
- CPU uwzględnia cykle wewnętrzne przed zapisami stosu przy przerwaniach, `PUSH`, `CALL` i `RST` oraz przed odczytami warunkowego `RET`. PPU uwzględnia wcześniejszy sygnał OAM STAT, opóźnienie przerwania VBlank i reset LY podczas ostatniej linii VBlank. Dokładność przejść na poszczególnych rewizjach nadal wymaga pomiarów.
- Po korektach OAM DMA i fazy zapisów CPU przechodzi 13/13 prób czasowania
  instrukcji Mooneye na DMG oraz 6/6 prób DMA na DMG i CGB. Nadal przechodzi
  13/13 prób timera Mooneye, w tym przeładowanie TIMA.
- APU zalicza 7/12 prób Blargg `dmg_sound` i 6/12 prób `cgb_sound`.
  Błędy obejmują rejestry, wyzwalanie długości oraz dostęp do wave RAM.
  Na CGB dodatkowo nie przechodzą próby licznika długości i rejestrów po
  wyłączeniu zasilania APU.
- Sprzętowe uszkadzanie OAM podczas niektórych dostępów CPU w DMG pozostaje
  niezaimplementowane. Zestaw Blargg `oam_bug` przechodzi 2/8 prób.
- Po korekcie dekodowania A8 w MBC2 i dodaniu mapowania MBC1M wszystkie 28 lokalnych testów mapperów Mooneye MBC1/2/5 przechodzi.

Od tego zestawienia zweryfikowano również trzy ekrany `rtc3test`. Pełne porównanie `gambatte` i pozostałych zestawów CGB pozostaje otwarte.

## Testy

- `tests/Emulation/WpfApp4.Emu.Cpu.Lr35902.Tests`
- `tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests`
- `tests/Emulation/WpfApp4.Emu.Machines.GameBoy.Tests`
- `tests/Modules/WpfApp4.Modules.GameBoy.Tests`

Testy używają syntetycznych ROM-ów i nie wymagają komercyjnych obrazów.

Cztery testy regresji obrazów Mealybug uruchamiają się po ustawieniu
`WPFAPP_MEALYBUG_ZIP` na ścieżkę do [archiwum testowego](https://github.com/mattcurrie/mealybug-tearoom-tests).
Porównują sumy SHA-256 pikseli RGB ze wzorcami DMG dla przełączania okna i WX=5 oraz CGB C/D dla przełączania okna. Kolory obu obrazów są normalizowane przed porównaniem.

Porównania CGB obejmują tryb zgodności DMG. Część plików referencyjnych jest oznaczona jako niedostępna i wymaga pominięcia. W diagnostyce czasowania należy uwzględnić mapowanie kolorów i osobne palety obiektów.

Model CGB-C można uruchomić przez parametr `cgbRevisionC` konstruktora maszyny. SCY jest wtedy odczytywany osobno dla obu płaszczyzn bitowych. Różnice czasowania okna i rejestrów pozostają otwarte. Domyślny model używa czasowania CGB-D.

Przy uruchamianiu gry DMG na CGB maszyna wybiera paletę z nagłówka
kartridża według tabeli startowej CGB. Uwzględnia kod wydawcy, sumę tytułu
i czwarty znak przy powtarzających się sumach. Dla pozostałych gier używa
palety domyślnej. Dane tabeli pochodzą z [kodu startowego SameBoy](https://github.com/LIJI32/SameBoy/blob/master/BootROMs/cgb_boot.asm).
Wybór palety przyciskami podczas startu nie jest emulowany.

Testy acid2 porównują pełne obrazy DMG, CGB w zgodności DMG i natywnego CGB
z referencjami autorów. Ustaw `WPFAPP_GAMEBOY_ACID2_DIR` na katalog
`roms/gameboy` i uruchom testy maszyny Game Boy w konfiguracji Release.

Testy Mooneye dla mapperów uruchamiają się po ustawieniu
`WPFAPP_GAMEBOY_MOONEYE_DIR` na katalog `roms/gameboy/mooneye-test-suite`.
Testy rtc3test wymagają `WPFAPP_GAMEBOY_RTC3_DIR` wskazującego
`roms/gameboy/rtc3test`. Wszystkie trzy ekrany RTC porównano z referencjami.
MBC3 zachowuje pełne pola 6/6/5 bitów, a zapis sekund zeruje licznik
podsekundowy. Nieprawidłowe wartości zawijają się na granicy pola bez przeniesienia.
[Opis rtc3test](https://github.com/aaaaaa123456789/rtc3test/blob/master/tests.md).

Sesja dolicza czas od ostatniego zapisu pliku bateryjnego przy jego wczytaniu.
Zatrzymany RTC pozostaje zatrzymany. Krok klatki ma limit jednego okresu
wideo także wtedy, gdy program wyłączy LCD.

W natywnym trybie CGB-C wynik `cgb-acid-hell` jest zgodny pikselowo z
[obrazem autora](https://github.com/mattcurrie/cgb-acid-hell/blob/master/img/reference.png).
Wyzerowanie `LCDC.4` podczas odczytu górnego bitplanu może ujawnić numer
następnego kafelka. Próba ze zmienioną kopią ROM-u, w której pominięto
zbocze na dwóch liniach, odtworzyła oba wcześniejsze błędne piksele
w WpfApp4 i SameBoy CGB-C.

Dla CGB-D test regresji zachowuje dotychczasową klatkę WpfApp4. Różni się
ona od obrazu autora w dwóch pikselach i od wyniku SameBoy CGB-D w 176.
Wynik dla tej rewizji wymaga porównania z fizycznym CGB-D.

W trybie zgodności DMG wyłączenie okna zachowuje warunek Y. Obrazy `m2_win_en_toggle` dla CGB C i D zgadzają się z referencjami po przeliczeniu palety.

Adres mapy oraz adresy obu płaszczyzn są wybierane przed odczytem VRAM, w osobnych taktach. Po wyłączeniu okna pobieranie tła wraca do kolumny ekranu. Testy obejmują zmianę SCY między wyborem adresu a odczytem oraz powrót z okna. [Opis faz pobierania w SameBoy](https://github.com/LIJI32/SameBoy/blob/master/Core/display.c) posłużył do porównania. Różnice obrazów Mealybug przy zmianach SCY i okna nadal występują.
