# Zaległości z roadmapy emulacji (do zrobienia)

## Cel i zakres

Dokument zbiera niezrealizowane jeszcze zadania z planu rozbudowy emulatorów i nowych maszyn (etapy 0–3), które pozostały otwarte po wdrożeniu maszyn niskim kosztem i domknięciu części braków w istniejących platformach. Nie powiela opisów ukończonych maszyn — stan wdrożony utrzymują [roadmapa maszyn](../machines-roadmap.md) i [checklista możliwości](../machine-capabilities-checklist.json).

## Stan

`plan` (Aktualizacja: 2026-12-18)

Próbkowanie SCY w DMG przy odczycie bitplanu zmniejszyło liczbę różniących się pikseli `m3_scy_change` z 1025 do 475. Wyniki CGB pozostały bez zmian. Nadal zgodnych jest 6 z 71 klatek Mealybug.

V9938 pomija zapis dla niedozwolonych kodów operacji logicznych 5–7 i 13–15. Testy PSET obejmują wszystkie 16 kodów. Zachowanie kodów niedozwolonych przyjęto zgodnie z [implementacją MAME](https://sources.debian.org/src/mame/0.289%2Bdfsg1-1/src/devices/video/v9938.cpp/). Pomiar sprzętowy tych kodów pozostaje otwarty.

Poprawiono dodatkowy zegar po ciasnym slocie VRAM zgodnie z [openMSX](https://github.com/openMSX/openMSX/blob/master/src/video/VDPAccessSlots.cc). Test LMMM obejmuje 64 rozmiary w SCREEN 8 ze sprite’ami i bez nich. Różnica względem pomiarów cmdcycles wynosi do 2 i 3 cykli Z80 odpowiednio. Pozostałe tryby wymagają porównania sprzętowego.

Dodano [porównanie Mealybug](../../../tools/diagnostics/mealybug-compare.py) dla lokalnych ROM-ów i obrazów. Po normalizacji palet zgodnych jest 33 z 71 klatek, a 2 referencje DMG-B wymagają osobnego modelu. Różnice czasowania pozostają otwarte.
Opcja `--match m3_wx_6_change --details` pozwala porównać pojedynczy ROM i wyświetlić współrzędne różniących się pikseli.

Dekoder hi-res Apple II stosuje filtr chrominancji o przybliżonym paśmie 0,55 MHz. Pomiar odpowiedzi konkretnego monitora i synchronizacji pozostaje otwarty.

Przygotowano [programy pomiarowe 486](../../../tools/diagnostics/i80486/README.md) i odtwarzanie 936 przypadków instrukcji rejestrowych i pamięciowych. Wykonanie programów w emulatorze potwierdza działanie generatora. Pomiar na fizycznym 486, tryb chroniony i cykle magistrali pozostają otwarte.

Przygotowano [program pomiarowy VDC](../../../tools/diagnostics/c128/README.md) do uruchomienia na C128. Pomiar sprzętowy pozostaje otwarty. MSX2 uwzględnia długość ramki PAL, sloty trybów tekstowych i graficznych oraz dodatkowe wyprzedzenie i pomijanie ciasnych slotów CPU według [pomiarów V9938](https://github.com/openMSX/openMSX/blob/master/src/video/VDPAccessSlots.cc). X68000 skaluje strojenie YM2151 według zegara odniesienia Yamaha. W Game Boyu poprawiono wybór kafelka po wyłączeniu okna i fazy zapisów rejestrów PPU. Porównania Mealybug DMG i CGB nadal wykazują różnice.

Test CPU 8502 odtwarza jakościową różnicę między zapisem z oczekiwaniem na VDC i bez niego według [publicznych prób sprzętowych](https://github.com/xahmol/VDCVICEtesting). Czas zajętości nadal wymaga pomiaru na urządzeniu.

Program pomiarowy VDC obejmuje też wypełnianie i kopiowanie bloków od 1 do 256 bajtów. Wykonanie PRG i wzrost czasu gotowości sprawdzono w emulatorze. MSX1 i MSX2 uwzględniają dodatkowy WAIT przy pobieraniu M1.

MSX2 przełącza siatkę slotów bitmapowych przed granicami obrazu. W X68000 poprawiono przebieg trójkątnego LFO, czułość PM, tłumienie poziomu i skalowanie obwiedni YM2151. Pomiar przebiegów na sprzęcie pozostaje otwarty.

Ponowne próbkowanie rozmiaru obiektu PPU przy odczycie każdej płaszczyzny zwiększyło zgodność Mealybug do 6 z 71 obrazów. Dwie referencje DMG-B pozostają bez osobnego modelu.

PPU sprawdza WY także przy wyłączonym oknie. Testy obejmują późniejsze włączenie okna oraz WX=166 na CGB w obu trybach. Zsynchronizowanie impulsu OAM STAT z VBlank pozwoliło uzyskać 9 zgodnych obrazów Mealybug z 71.

Stan VRAM po starcie obejmuje logo z nagłówka i znak ®. Próbkowanie SCX podczas pierwszego widocznego pobrania kafelka dało zgodność `m3_scx_low_3_bits` na DMG i CGB C/D.

Wcześniejsze pobieranie obiektów przyciętych przy lewej krawędzi zwiększyło zgodność do 14 z 71 obrazów. Pozostałe różnice można sprawdzać opcją `--details` skryptu Mealybug.

Rozliczanie oczekującego cyklu odczytu CPU i wyrównanie fazy palety o jeden dot dały zgodność `m3_obp0_change` na DMG i CGB C/D. Różnice `m3_bgp_change` spadły na DMG z 4059 do 21 pikseli, a na CGB-C z 2437 do 22. Przesunięcie fazy przyjęto na podstawie obrazów Mealybug.

Opóźnienie impulsu OAM STAT linii 0 o cztery doty usunęło różnice pierwszej linii prób palet. `m3_bgp_change` i `m3_bgp_change_sprites` są teraz zgodne pikselowo na DMG i CGB C/D.

Próbkowanie SCX przy aktywacji WX=0 i dodatkowy dot restartu dla niezerowego SCX dały zgodność `m3_window_timing_wx_0` na DMG i CGB C/D. Faza zapisu SCX została wyrównana względem PPU według prób Mealybug.

Generator 486 obejmuje też 32-bitowy segment kodu chronionego i powrót do DOS-u. Opcja `--paging` uruchamia pomiar z mapowaniem tożsamościowym. Opcja `--page-fault` sprawdza zapis do strony tylko do odczytu i obsługę wyjątku. Przejście, wyniki, bity tablic stron i zapis plików sprawdzono w emulatorze dla operandów 8, 16 i 32 bitów. Pomiar na fizycznym 486, pozostałe błędy stron, poziomy uprzywilejowania i cykle magistrali pozostają otwarte.

Poprawiono fazę zapisu WX i anulowanie przyciętego pobrania przed odczytem numeru kafelka. `m3_window_timing` jest zgodny na DMG i CGB C/D. Próby zmian WX=4 i WX=5 są zgodne na DMG.

MSX2 nie dolicza już wydłużenia cyklu bitmapowego po przełączeniu aktywnego polecenia do trybu znakowego lub tekstowego. Test obejmuje oba rodzaje siatki według tabel openMSX.

W DMG wybór mapy LCDC jest próbkowany przy odczycie numeru kafelka. Próba `m3_lcdc_bg_map_change` jest zgodna pikselowo.

X68000 przekazuje osobne kanały YM2151 i ADPCM do odtwarzacza oraz WAV. Testy obejmują kierowanie i odtworzenie zakolejkowanych próbek. Wbudowany MCP potwierdził dostępność instancji X68000. Kalibracja przebiegów względem sprzętu pozostaje otwarta.

Dodano [wzorzec NTSC Apple II](../../../tools/diagnostics/apple2/README.md) i narzędzia porównania próbek kompozytowych oraz dopasowania filtru chrominancji do pomiaru odbiornika. Listing sprawdzono w emulatorze z ROM-em Apple II Plus. Testy dopasowania używają danych syntetycznych. Pomiar sprzętowy pozostaje otwarty.

Dodano wzorzec wydruku Silentype i porównanie gęstości skanu z obrazem modelu. Listing sprawdzono z ROM-em karty, a test temperatur obejmuje grzanie, chłodzenie i odtworzenie stanu. Kalibracja rzeczywistego wydruku pozostaje otwarta.

## Kryteria ukończenia i otwarte zadania

### 1. Duże zadania z Etapu 3

- [ ] **Commodore 128 (`c128`)**: MMU, przełączanie 8502/Z80 i VDC 8563 działają. Start BASIC, GO64 i CP/M z `DIR` potwierdzono również przez procesor stacji 1571 z ROM-em 310654-05. Poprawiono synchronizację CNT i sygnały byte-ready. Dodano liczniki rastra VDC, testy zmian rejestrów oraz odrzucanie zapisów podczas zajętości na podstawie [zgłoszenia z testem sprzętowym](https://sourceforge.net/p/vice-emu/bugs/2049/). Uwzględniono mapowanie DRAM, odstęp wierszy i kolory bitmap. Pozostaje kalibracja długości i skutków zajętości VDC na sprzęcie.
- [ ] **MSX2 (`msx2`)**: V9938, SCREEN 5–8, mapper i arbitraż slotów VRAM są dostępne. Poprawiono przycinanie poleceń, LINE, SRCH i atrybuty TEXT2. Porównano LMMM, HMMM, YMMM, HMMV, LMMV i LINE z pomiarami sprzętowymi cmdcycles oraz uwzględniono wydłużone cykle pamięci. Testy obejmują 4×4, 8×8, 4×8 i 8×4, a dla LMMM wszystkie rozmiary 1–8 w SCREEN 8 ze sprite’ami i bez nich. Maksymalna różnica wynosi 3 cykle Z80. Dodano opóźnienie rejestracji żądania CPU i bufor kolejnego żądania według openMSX. Pozostaje sprawdzenie pozostałych trybów i arbitrażu CPU ze sprzętem.
- [ ] **Sharp X68000 (`x68000`)**: CRTC, TVRAM, GVRAM, sprite, FDC/DMA i FM/ADPCM są dostępne. Human68k 3.02 ładuje się do RAM. Test `ver` potwierdza odbiór klawiszy i zmianę TVRAM. Poprawiono sygnały CRTC przy przeplocie i podwójnym skanowaniu oraz maski odczytu według MAME. Wyciszenie YM2151 zachowuje pracę operatorów. DMA ADPCM jest taktowane zegarem dekodera niezależnie od próbek wyjściowych. Pozostaje sprzętowe sprawdzenie dokładności sygnałów i audio.
- [ ] **IBM PC 386/486 (`pc`)**: pełny korpus 80386EX w trybie rzeczywistym zaliczył 1 750 577 wektorów. Wspólne instrukcje zaliczyły też testy na 486. XADD i CMPXCHG sprawdzono dla wszystkich 65 536 par operandów bajtowych każda, wraz z flagami. Sprawdzono też cykl zapisu CMPXCHG po nieudanym porównaniu. Diagnostyka i rozruch FreeDOS w aplikacji przeszły na profilach 386, 486SX, DX i DX2. Programy [pomiarowe 80486](../../../tools/diagnostics/i80486/README.md) wykonano w emulatorze dla trzech szerokości. Odtwarzanie sprawdza kompletność rekordów. Pozostaje pozyskanie i odtworzenie wyników z fizycznego 80486.

### 2. Drobniejsze luki w istniejących maszynach (Etap 1 i 3.3)

- [x] **Apple II (`apple2`)**: `profilePersistence` działa przez wspólny `RasterMachineViewModel`. Test `SelectedProfile_IsPersistedAndRestored` przeszedł.
- [x] **Apple II (`apple2`)**: testy bootstrapu Disk II 16/13, startu DOS 3.3, `SAVE`/`LOAD` i ścieżek `PR#1`/`IN#2` z lokalnymi ROM-ami. Bootstrap 13-sektorowy sprawdzono na syntetycznym sektorze.
- [ ] **Apple II (`apple2`)**: Silentype tworzy wydruk z rzeczywistego ROM-u dzięki przybliżonej mechanice i modelowi cieplnemu. Hi-res skanuje pamięć w cyklach CPU i dekoduje aktywny sygnał NTSC kwadraturowo. Pozostają pomiary synchronizacji, filtru odbiornika i kalibracja wydruku.
- [x] **Sinclair ZX80 / ZX81 (`zx80`, `zx81`)**: testy `SAVE`/`LOAD` programu z BASIC-a przez `TypeText` z lokalnymi ROM-ami.
- [x] **ZX Spectrum (`zxspectrum`)**: zapis `.trd` i `.scl`, stan ZX Interface 1 / Microdrive oraz test startu `+2`.
- [x] **Commodore 64 (`c64`)**: wskazywanie myszą 1351 i piórem świetlnym przez `HostMouseBehavior` i `EmulatorViewModel`. Testy widoku i wejścia przeszły.
- [ ] **Nintendo Game Boy Color (`gameboy`)**: poprawiono fazy pobierania danych PPU, okno WX=6, STAT i czasowanie stosu CPU. Dodano zgodność DMG na CGB i próbkowanie SCY dla CGB-C. Rozdzielono wybór adresów mapy i płaszczyzn od odczytu VRAM oraz poprawiono powrót do kolumny tła po wyłączeniu okna. Zapis STAT na DMG generuje teraz impuls źródeł przerwania. Porównania Mealybug nadal wykazują różnice czasowania okna i rejestrów w DMG oraz CGB C/D.

### 3. Porządki współdzielonych układów (Etap 0 — uwaga techniczna)

- [x] Układy są we współdzielonych projektach urządzeń. `Tms9918a` i `Sn76489Psg` należą do `Devices.TexasInstruments`, `Z80Pio` i `Z80Sio` do `Devices.Zilog`, a `Mos6551` do `Devices.MosTechnology`. Sprawdzono pojedyncze definicje i referencje konsumentów.

### 4. Weryfikacja UI na żywo przez MCP

- [x] Zweryfikowano przez MCP zrzuty widoków ColecoVision, SG1000, Atari 5200, COSMAC VIP, Master System, CoCo i Apple II/IIe. Sprawdzono włączenie scanlines i domyślną geometrię CRT 4:3 w Apple II/IIe.

## MCP

Weryfikacja otwartych punktów UI i runtime powinna odbywać się przez wbudowany serwer `wpfapp4-runtime` (`emulator_control`, `emulator_media`, `ui_interact`, `window_control`).

## Powiązane materiały

- [Roadmapa maszyn](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [Inwentarz układów](../chips/inventory.md)
- [Indeks planów emulacji](README.md)
