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

Opcja `--alignment` porównuje przesunięcia obrazu do dwóch pikseli w obu osiach,
pomijając wspólny margines. Pozwala odróżnić przesunięcie całego obrazu od różnic
kolorów. W próbach SCY dla DMG i CGB najlepsze przesunięcie wyniosło (0, 0).
Zmiana fazy zapisu SCY na DMG o −1, +1, +2 i +3 doty zwiększyła różnicę
z 600 odpowiednio do 2473, 1226, 5242 i 6387 pikseli. Te warianty odrzucono.

Opcja `--details` wypisuje współrzędne i kolory pierwszych ośmiu różniących się pikseli każdego obrazu.

Opcja `--rows` podaje zakresy linii z różnicami i liczbę różniących się pikseli w każdym zakresie.

CPU odczytuje magistralę na początku cyklu M i rozlicza pozostały czas przed kolejnym dostępem. Fazę zapisu palety wyrównano o jeden dot do fazy wyjściowej PPU na podstawie obrazów Mealybug. Impuls OAM STAT linii 0 występuje cztery doty po zawinięciu ramki. Próby `m3_bgp_change`, `m3_bgp_change_sprites` i `m3_obp0_change` są zgodne pikselowo na DMG i CGB C/D.

Przy WX=0 PPU pobiera bieżące dolne bity SCX w chwili aktywacji okna. Niezerowy SCX wydłuża restart o jeden dot. `m3_window_timing_wx_0` jest zgodny pikselowo na DMG i CGB C/D. Faza zapisu SCX została wyrównana względem zatrzasku PPU na podstawie prób Mealybug.

Zmiana WX przed odczytem numeru przyciętego kafelka może anulować pobranie okna. Po odczycie kafelek pozostaje w kolejce. Próby `m3_window_timing` są zgodne na DMG i CGB C/D, a `m3_wx_4_change` i `m3_wx_5_change` na DMG.

Rozmiar obiektu z LCDC jest próbkowany przy odczycie każdej płaszczyzny. Test obejmuje zmianę rozmiaru pomiędzy odczytami i odtworzenie migawki. W próbie Mealybug `m3_lcdc_obj_size_change_scx` obrazy CGB C i D są zgodne pikselowo.

Warunek WY jest sprawdzany na początku linii także przy wyłączonym oknie, zgodnie z [Pan Docs](https://eldred.fr/pandocs/Window.html). Test obejmuje późniejsze włączenie okna. Impuls OAM STAT przy wejściu w VBlank jest zgłaszany razem z VBlank. Testy Mealybug `m2_win_en_toggle` i `m3_lcdc_win_en_change_multiple` są zgodne pikselowo na DMG i CGB C/D.

Stan po starcie zawiera rozwinięte kafelki logo z nagłówka kartridża i znak ®. PPU próbkuje dolne bity SCX podczas pierwszego widocznego pobrania kafelka. Test `m3_scx_low_3_bits` jest zgodny pikselowo na DMG i CGB C/D.

Obiekty przycięte przy lewej krawędzi są pobierane przed pierwszym widocznym pikselem. Test obejmuje zmianę rozmiaru LCDC po pobraniu oraz odtworzenie migawki. `m3_lcdc_obj_size_change` jest zgodny pikselowo na CGB C/D.

Opadające zbocze `TILE_SEL` podczas odczytu płaszczyzny uwzględnia różnicę CGB-C i CGB-D. Testy obejmują obie płaszczyzny i zapis stanu w trakcie odczytu. Nietypowe konflikty przy włączaniu bitu i w podwójnej prędkości pozostają do sprawdzenia według [notatek Mealybug](https://github.com/mattcurrie/mealybug-tearoom-tests/blob/master/the-comprehensive-game-boy-ppu-documentation.md#tile_sel-bit-4).

DMG próbkuje wybór mapy LCDC przy odczycie numeru kafelka. Próba `m3_lcdc_bg_map_change` jest zgodna pikselowo na DMG. CGB zachowuje wcześniejszy moment wyboru mapy. Pełne porównanie obejmuje 33 zgodne obrazy z 71, a dwie referencje DMG-B wymagają osobnego modelu.

Wyłączenie obiektów na DMG przerywa trwające pobieranie. Numer kafelka i
atrybuty OAM są odczytywane podczas pobierania obiektu, dzięki czemu zmiany
DMA po skanowaniu Y/X mogą wpłynąć na obraz. Test obejmuje zmianę OAM po
skanowaniu. W próbie `m3_lcdc_obj_en_change_variant` liczba różniących się
pikseli DMG spadła ze 196 do 148.


Zmiana TILE_SEL podczas odczytu płaszczyzny na CGB może wykorzystać poprzedni bajt z magistrali VRAM. PPU zachowuje ten bajt w migawce. Testy obejmują zmianę w obu kierunkach i odtworzenie stanu. Pełne porównanie Mealybug daje 37 z 71 zgodnych obrazów, dwa obrazy są niedostępne. Próby TILE_SEL nadal wykazują różnice względem sprzętu.

DMG próbkuje górne bity SCX przy odczycie numeru kafelka. W próbie `m3_scx_high_5_bits` różnica spadła z 65 do 35 pikseli. CGB zachowuje adres z poprzedniego dotu.

DMG próbkuje wtedy również wiersz mapy z SCY. W `m3_scy_change` różnica spadła z 626 do 600 pikseli. CGB zachowuje poprzednią fazę wyboru mapy.

Wybór mapy tła i okna na CGB dociera do fetchera z opóźnieniem jednego dotu. Migawka zachowuje oczekującą zmianę. Próby `m3_lcdc_bg_map_change`, `m3_lcdc_bg_map_change2` i `m3_lcdc_win_map_change2` są zgodne pikselowo.

Konflikt odczytu górnej płaszczyzny TILE_SEL na CGB-D zachowuje przekierowany bajt na magistrali. Test sprawdza jego wartość i odtworzenie migawki. Próby obrazowe TILE_SEL nadal wykazują różnice.

Na CGB-C opadające zbocze TILE_SEL podczas odczytu górnej płaszczyzny może wpłynąć na następny kafelek. Stan oczekującego odczytu jest zapisywany w migawce. `cgb-acid-hell` jest zgodny z referencją na CGB-C; CGB-D zachowuje dwie różnice względem obrazu autora.

OAM DMA przełącza stronę źródłową na granicy cyklu M. Przy restarcie poprzedni transfer trwa do przełączenia. Zapisy CPU do OAM są próbkowane na początku cyklu M. Testy Mooneye startu, restartu i końca DMA przechodzą na DMG i CGB, a 13 prób czasowania instrukcji stosu i skoków przechodzi na DMG.

Przy wyłączonym tle DMG przekazuje indeks koloru 0 przez paletę BGP. Test obejmuje paletę, w której kolor 0 jest ciemny. Pełne porównanie Mealybug nadal daje 37 z 71 zgodnych obrazów.

Zmiana WX przed odczytem numeru kafelka może anulować także pobranie okna w widocznej części linii DMG. PPU wznawia tło we właściwej kolumnie. Test obejmuje zapis przed odczytem i po nim oraz odtworzenie migawki. Próba `m3_wx_6_change` jest teraz zgodna pikselowo. Pełne porównanie daje 38 z 71 zgodnych obrazów.

CGB odczytuje wybór mapy pierwszego kafelka okna przy odczycie numeru kafelka. Próba `m3_lcdc_win_map_change` jest zgodna na CGB C/D. Pełny zestaw daje 40 z 71 zgodnych obrazów. Opcja `--details` pokazuje także granice obszaru różnic.

Górne bity SCX docierają do adresowania mapy CGB z opóźnieniem jednego dotu. Migawka v12 zachowuje oczekującą zmianę i odczytuje starsze migawki CGB. Próby `m3_scx_high_5_bits` i `m3_scx_high_5_bits_change2` są zgodne na dostępnych referencjach CGB. Pełny zestaw daje 45 z 71 zgodnych obrazów.

Ponowne dopasowanie WX na granicy kafelka wstawia kolor 0 bez pobrania piksela z kolejki także na CGB. Próba `m3_wx_4_change_sprites` jest zgodna na CGB C/D i DMG.

Przy podwójnej prędkości CGB zapis LCDC zachowuje stare bity włączenia LCD i priorytetu tła przez dwa cykle CPU. Test sprawdza kolejność i czas obu zapisów według [SameBoy](https://github.com/LIJI32/SameBoy/blob/master/Core/sm83_cpu.c). Pomiar sprzętowy tego zachowania pozostaje otwarty.

Wcześniejszy zapis SCX na DMG i próbkowanie dolnych bitów na początku pobrania pierwszego widocznego kafelka wyrównały `m3_scx_high_5_bits`. Próba `m3_scx_low_3_bits` pozostała zgodna. Pełny zestaw daje 46 z 71 zgodnych obrazów.

Opcja `--diff-dir <katalog>` w `tools/diagnostics/mealybug-compare.py` zapisuje dla różniących się klatek PNG z referencją, obrazem emulatora i czerwoną maską różnic. Palety CGB są normalizowane przed porównaniem. Przykład `python tools/diagnostics/mealybug-compare.py --match m3_lcdc_obj_size_change --diff-dir obj/mealybug`.

Pełną regresję liczby różniących się pikseli można sprawdzić poleceniem `python tools/diagnostics/mealybug-compare.py --baseline tools/diagnostics/mealybug-baseline.json`. Brak klatki lub wzrost liczby różnic powoduje błąd. Opcja `--record-baseline` zapisuje nową bazę po zweryfikowaniu poprawy. Zgodność całego zestawu nadal wymaga zerowych różnic na wszystkich modelowanych klatkach.

DMG może wstawić zerowy piksel przy dopasowaniu WX, gdy okno jest wyłączone.
Wyłączenie okna podczas jego początkowego pobrania blokuje to wstawienie do
końca transferu linii. Testy obejmują zapis i odtworzenie tego stanu według
[modelu SameBoy](https://github.com/LIJI32/SameBoy/issues/278).

[Porównanie eksperymentalne DMG-B](../../../tools/diagnostics/mealybug-compare.py)
uruchom opcją `--compare-dmg-b`. Używa obecnego modelu DMG jako punktu
odniesienia. Próby BG_EN i WIN_EN dały odpowiednio 843 i 512 różniących się
pikseli. Opcja nie może zapisywać ani weryfikować bazowej zgodności.

`--revision-diff` klasyfikuje piksele, w których referencje DMG-B i DMG-blob
się różnią. Dla BG_EN emulator odtworzył 228 pikseli blob i 0 pikseli B.
Dla WIN_EN odtworzył 2 piksele blob i 1 piksel B. Wynik pomaga oddzielić
różnice rewizji od błędów wspólnych obu obrazów.

Opóźnienie SCY w CGB odpowiada dwóm cyklom CPU. Przy podwójnej prędkości
jest to jeden dot PPU. Test obejmuje oba tryby i odtworzenie migawki przed
zastosowaniem zapisu. Brakuje osobnego pomiaru sprzętowego tego przypadku.

Opcja `--row-alignment` porównuje przesunięcia poziome osobno dla każdej linii.
W próbie `m3_lcdc_win_en_change_multiple_wx` wskazała częściową poprawę
wyrównania linii 2, 8–10 i 33. Pozostałe różnice wymagają analizy czasowania.

Zapis LCDC przy podwójnej prędkości CGB zachowuje dwufazowy przebieg również
gdy LCDC jest drugim bajtem zapisu 16-bitowego. Test CPU sprawdza oba momenty
zapisu i łączną liczbę cykli. [Model konfliktu SameBoy](https://github.com/LIJI32/SameBoy/blob/master/Core/sm83_cpu.c)
stanowi podstawę tego zachowania.

Referencje Mealybug oznaczone `cgb_c` i `cgb_d` używają tutaj ROM-ów z flagą
CGB równą zero, czyli trybu zgodności DMG. Wyniki nie potwierdzają zachowania
tych samych zapisów w natywnym trybie kolorowym.

W trybie 3 DMG zapis zmieniający BG_EN uwzględnia wcześniejszą fazę konfliktu
LCDC. W `m3_lcdc_bg_en_change` różnica spadła z 615 do 171 pikseli.
Fazę skalibrowano względem Mealybug. Wcześniejsze wyłączenie BG_EN podczas
konfliktu zmniejszyło różnicę dalej, do 4 pikseli. To przybliżenie fazy na DMG;
pełny zestaw nadal daje 46/71 zgodnych klatek.

W CGB przy normalnej prędkości przesunięcie zapisu BG_EN o jeden dot w trybie 3
wyrównało trzy próby Mealybug na CGB-C/D w trybie zgodności DMG. Pełny zestaw
daje 49/71 zgodnych klatek. Natywny tryb CGB wymaga osobnego pomiaru.

Rozdzielenie fazy SCY dla dolnego i górnego bitplanu DMG zmniejszyło różnicę
`m3_scy_change` z 600 do 541 pikseli. Górny bitplan zachowuje adres z fazy
przygotowania. Test sprawdza zapis SCY między przygotowaniem a odczytem.
Fazy są przybliżeniem skalibrowanym względem Mealybug.

Na DMG okno może rozpocząć się o jeden piksel później, gdy WX nie zmienił się
w bieżącym dot. Uwzględnienie tego porównania zmniejszyło różnicę
`m3_lcdc_win_en_change_multiple_wx` z 511 do 369 pikseli. Zapis WX blokuje
opóźnione dopasowanie przez jeden dot. Pełny zestaw Mealybug nie wykazał regresji.

Późne dopasowanie może przesunąć pozycję LCD względem PPU. Model powtarza
ostatni piksel na końcu linii i zachowuje przesunięcie w stanie zapisu.
Różnica tej próby spadła z 369 do 366 pikseli.

W CGB zapis OPRI po starcie zmienia odczyt rejestru, zachowując priorytet
obiektów wybrany podczas startu. Stan zapisu przechowuje oba stany osobno.
Model przyjmuje priorytet OAM dla trybu kolorowego i priorytet X dla zgodności
DMG, zgodnie z [sekwencją startową](https://gbdev.io/pandocs/Power_Up_Sequence.html).
Zachowanie OPRI po starcie opisują też [Pan Docs](https://gbdev.io/pandocs/CGB_Registers.html#ff6c--opri-cgb-mode-only-object-priority-mode).

HDMA w HBlank czeka podczas HALT i wznawia się po włączonym przerwaniu.
Test integracyjny odtwarza [MagenTests 0.5.0](https://github.com/alloncm/MagenTests/releases/tag/0.5.0)
i sprawdza, czy drugi transfer pozostawia mapę kafelków bez zmian.
Ustaw `WPFAPP_MAGEN_HDMA_ROM` na ścieżkę do `hblank_vram_dma.gbc` i uruchom
`dotnet test tests/Emulation/WpfApp4.Emu.Machines.GameBoy.Tests --filter FullyQualifiedName~MagenHdmaTests`.

Transfer jednego bloku HDMA zatrzymuje CPU na 32 takty w zwykłej prędkości
lub 64 takty w podwójnej. PPU i APU pracują dalej, a timer i port szeregowy
odmierzają takty CPU. Model kopiuje blok na początku tego okresu. Pozostały
czas zatrzymania jest zachowywany w stanie magistrali.

Zapisy DIV, TIMA, TMA i TAC są wykonywane na początku cyklu zapisu CPU.
Podczas przeładowania TIMA zapis TIMA jest ignorowany, a zapis TMA
aktualizuje oba rejestry. Stan zapisu zachowuje tę fazę. Wszystkie 13 prób
timera z zestawu Mooneye przechodzi na modelu DMG po ustawieniu
`WPFAPP_GAMEBOY_MOONEYE_DIR`.

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [game-boy](../game-boy.md)
