# MSX2

**ID** msx2  
**Moduł** WpfApp4.Modules.Msx2  
**Stan** obowiązuje

## Zakres

Profil `cbios-msx2` używa Z80 3,58 MHz, V9938 z 128 KiB VRAM, AY-3-8910 i 512 KiB RAM z mapperem. Slot 0 zawiera główny BIOS i logo, slot 1 jest gniazdem kartridża, a rozszerzony slot 3 zawiera sub-ROM w 3-0 i mapper w 3-2. Porty FCh–FFh wybierają segmenty RAM. Slot 2 pozostaje pusty.

V9938 obsługuje porty 98h–9Bh, paletę, przerwania pionowe i liniowe, tryby tekstowe i graficzne do SCREEN 8 oraz polecenia przesyłania i rysowania w trybach bitmapowych. Stan polecenia, rejestry mappera i VRAM są zapisywane w migawce. Migawki MSX1 zachowują format wersji 1.

Profil nie ma dodatkowej pamięci VRAM. Polecenia wybierające tę pamięć odczytują `FFh` i pomijają zapisy do pamięci podstawowej, zgodnie z [modelem openMSX](https://github.com/openMSX/openMSX/blob/master/src/video/VDPCmdEngine.cc).

## Uruchomienie i ograniczenia

W katalogu `roms/msx` umieść pliki C-BIOS `cbios_main_msx2.rom`, `cbios_logo_msx2.rom` i `cbios_sub.rom`. Są dostępne w [wydaniu C-BIOS](https://sourceforge.net/projects/cbios/files/cbios/0.29/). Test startu sprawdza ekran przy obecności plików. Z poziomu aplikacji wybierz MSX2 i w razie potrzeby wstaw kartridż `.rom`.

Test Release z otwartym C-BIOS potwierdził uruchomienie ekranu. Pliki można wskazać przez `MSX2_CBIOS_DIR`. Test nie potwierdza pełnej zgodności z oryginalnym BIOS-em MSX2.

Renderowanie i przerwania są rozliczane liniami. Dostęp CPU i poleceń do VRAM korzysta ze wspólnych slotów w linii, z pierwszeństwem CPU. Migawki zachowują oczekujące operacje i odczytane dane. Opóźnienia poleceń oparto na [pomiarach openMSX](https://openmsx.org/vdp-vram-timing/vdp-timing.html). Opóźnienie startu poleceń i dostęp przy wyłączonych sprite w trybach znakowych pozostają przybliżone. Interlace, tryby zewnętrznego obrazu, light pen i drugi kartridż nie są emulowane. Szczegóły rejestrów i poleceń opisuje [podręcznik V9938](https://map.grauw.nl/resources/video/yamaha_v9938.pdf).

Testy regresji obejmują przycinanie kopiowania do granic źródła, kierunek wsteczny oraz zachowanie flagi BD po wyszukiwaniu. Zachowanie porównano z [silnikiem poleceń openMSX](https://github.com/openMSX/openMSX/blob/master/src/video/VDPCmdEngine.cc).

Tryby tekstowe korzystają z harmonogramu slotów tekstowych, a tryby graficzne znakowe z włączonymi sprite z harmonogramu znakowego opisanego w [pomiarach V9938](https://openmsx.org/vdp-vram-timing/vdp-timing-2.html). SCREEN 4 i wyłączone sprite pozostają przybliżeniem. Testy obejmują też atrybuty migania w trybie 80 kolumn i rysowanie linii w obu orientacjach.

Pomiary [cmdcycles](https://github.com/bengalack/cmdcycles) na Philipsie NMS-8245 posłużyły do porównania wpływu aktywnego obrazu na LMMM, HMMM, YMMM i LINE w SCREEN 8. Testy obejmują 228 faz startu i rozmiary 4×4 oraz 8×8. Opóźnienia startowe i odstępy dostępu oparto na [modelu openMSX](https://github.com/openMSX/openMSX/blob/master/src/video/VDPAccessSlots.hh). Licznik poleceń uwzględnia wydłużone cykle pamięci w wygaszaniu poziomym. Porównanie odejmuje czas przy wyłączonym obrazie, aby ograniczyć wpływ kosztu operacji wejścia i wyjścia. Dane cmdcycles udostępniono na licencji CC BY-SA 4.0.

Harmonogram slotów rozróżnia tryby znakowe, tekstowe i bitmapowe z włączonymi lub wyłączonymi sprite’ami. R9 bit 1 wybiera 262 linie NTSC lub 313 linii PAL od następnej ramki. Migawki zachowują aktywną długość ramki. Reguły slotów odpowiadają [openMSX](https://github.com/openMSX/openMSX/blob/master/src/video/VDPAccessSlots.cc).

Siatka dostępu bitmapowego przełącza się 40 zegarów przed granicą widocznego obrazu. Testy obejmują początek i koniec obrazu dla 192 i 212 linii w PAL i NTSC, zgodnie z [pomiarem opisanym przez openMSX](https://github.com/openMSX/openMSX/blob/master/src/video/VDP.hh).

Wskaźnik VRAM jest próbkowany i zwiększany przy obsłużeniu slotu. W trybach zgodnych z MSX1 zawija się w obrębie strony 16 KiB, a tryby V9938 przenoszą bit do R14. Testy obejmują zmianę adresu podczas oczekiwania i odtworzenie migawki. Reguły pochodzą z [modelu openMSX](https://github.com/openMSX/openMSX/blob/master/src/video/VDP.cc).

Żądanie CPU uwzględnia opóźnienie rejestracji i wyprzedzenie slotu opisane w openMSX. Model zachowuje drugie oczekujące żądanie i odrzuca zbyt wczesne. Testy obejmują oba przypadki i odtworzenie migawki. Dokładne granice arbitrażu nadal wymagają porównania z pomiarem sprzętowym.

MSX2 synchronizuje urządzenia do T-stanu dostępu portowego Z80. Testy obejmują odczyt VBlank w trakcie `IN` i kolejne iteracje `OTIR`. Pozostała część instrukcji przesuwa zegar po jej zakończeniu. MSX1 i MSX2 doliczają jeden stan WAIT do każdego pobrania M1, również przy prefiksach i podczas HALT. Potwierdzenie przerwania zachowuje nominalny czas Z80. Czasy porównano z [tabelą Z80](https://map.grauw.nl/resources/z80instr.php) i [openMSX](https://github.com/openMSX/openMSX/blob/master/src/cpu/Z80.hh).

## MCP

`machines_control` dodaje maszynę typu `msx2`. `emulator_control` udostępnia profil, reset i stan pracy, `emulator_media` obsługuje kartridż, a `screen_screenshot` zapisuje obraz.

## Powiązane materiały

- [Indeks maszyn](README.md)
- [MSX1](msx.md)
- [Roadmapa](../machines-roadmap.md)
