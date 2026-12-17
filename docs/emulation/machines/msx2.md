# MSX2

**ID** msx2  
**Moduł** WpfApp4.Modules.Msx2  
**Stan** obowiązuje

## Zakres

Profil `cbios-msx2` używa Z80 3,58 MHz, V9938 z 128 KiB VRAM, AY-3-8910 i 512 KiB RAM z mapperem. Slot 0 zawiera główny BIOS i logo, slot 1 jest gniazdem kartridża, a rozszerzony slot 3 zawiera sub-ROM w 3-0 i mapper w 3-2. Porty FCh–FFh wybierają segmenty RAM. Slot 2 pozostaje pusty.

V9938 obsługuje porty 98h–9Bh, paletę, przerwania pionowe i liniowe, tryby tekstowe i graficzne do SCREEN 8 oraz polecenia przesyłania i rysowania w trybach bitmapowych. Stan polecenia, rejestry mappera i VRAM są zapisywane w migawce. Migawki MSX1 zachowują format wersji 1.

## Uruchomienie i ograniczenia

W katalogu `roms/msx` umieść pliki C-BIOS `cbios_main_msx2.rom`, `cbios_logo_msx2.rom` i `cbios_sub.rom`. Są dostępne w [wydaniu C-BIOS](https://sourceforge.net/projects/cbios/files/cbios/0.29/). Test startu sprawdza ekran przy obecności plików. Z poziomu aplikacji wybierz MSX2 i w razie potrzeby wstaw kartridż `.rom`.

Renderowanie i przerwania są rozliczane liniami. Czas poleceń VDP jest przybliżony, bez arbitrażu dostępu CPU do VRAM i dokładności wewnątrz linii. Interlace, tryby zewnętrznego obrazu, light pen i drugi kartridż nie są emulowane. Szczegóły rejestrów i poleceń opisuje [podręcznik V9938](https://map.grauw.nl/resources/video/yamaha_v9938.pdf). Model czasu dostępu porównano z [pomiarem openMSX](https://openmsx.org/vdp-vram-timing/vdp-timing.html).

## MCP

`machines_control` dodaje maszynę typu `msx2`. `emulator_control` udostępnia profil, reset i stan pracy, `emulator_media` obsługuje kartridż, a `screen_screenshot` zapisuje obraz.

## Powiązane materiały

- [Indeks maszyn](README.md)
- [MSX1](msx.md)
- [Roadmapa](../machines-roadmap.md)
