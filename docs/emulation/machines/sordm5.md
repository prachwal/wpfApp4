# Sord M5

## Cel i zakres

Karta modułu `WpfApp4.Modules.SordM5` obejmuje profile `sordm5` i `sordm5-32k`.

## Stan

Obowiązuje. Opcjonalny SI-5 udostępnia port szeregowy przez 8251.

## Sprzęt i nośniki

- Z80 pracuje przy 3,579545 MHz. VDP TMS9918A i PSG SN76489 obsługują obraz i dźwięk.
- Kaseta CAS z nagłówkiem `SORDM5` jest odtwarzana jako przebieg modulowany. Bit 0 odczytu portu `0x50` udostępnia wejście kasety, a bit 1 zapisu steruje silnikiem. Stan kasety zachowuje pozycję i poziom sygnału.
- Centronics przyjmuje dane przez zapis `0x40`. Bit 0 zapisu `0x50` steruje strobe, a bit 1 odczytu `0x50` udostępnia BUSY drukarki. Wydruk odbiera `PrinterHost`.
- SI-5 udostępnia dane i sterowanie 8251 na portach `0x60/0x61`, z lustrami do `0x6F`. CTC 2 dostarcza zegar, a odwrócone RxRDY trafia do CTC 1. Rozszerzenie włącza się w panelu maszyny lub przez MCP.
- FD-5 zawiera osobny Z80 4 MHz, ROM 16 KB, PPI 8255 i µPD765. Lokalny `roms/sordm5/fd5.rom` podłącza płytę przy tworzeniu maszyny. PPI jest dostępny dla M5 na portach `0x70–0x73`. Procesor FD-5 używa portów `0x00/0x01` dla FDC, `0x10/0x20/0x30` dla komunikacji, `0x40` dla silnika i `0x50` dla TC.
- Napęd przyjmuje obrazy 160 lub 320 KiB, 40 ścieżek i 16 sektorów po 256 bajtów na stronę. Zmiany pozostają w pamięci do zapisu obrazu.

## Ograniczenia

Nagrywanie kasety przechwytuje MIC portu `0x50` podczas pracy silnika i eksportuje PCM WAV. Model SI-5 przesyła bajty w trybie asynchronicznym. ROM terminala SI-5 pozostaje niepotwierdzony. Odbiór FD-5 z rzeczywistym ROM i programem dyskowym wymaga osobnego sprawdzenia. Obrazy sektorowe nie zachowują fizycznych danych ścieżek i CRC.

## MCP

`emulator_media` udostępnia montowanie, wysuwanie i zapis dysku oraz sterowanie kasetą. `emulator_control` obsługuje stan maszyny. Dostępność napędu zależy od lokalnego ROM FD-5.

Rozszerzenie `si-5` włącza `set_expansion`. Po włączeniu panel szeregowy udostępnia urządzenia obsługiwane przez `serial_attach`.

## Źródła

- [Mapowanie M5 i FD-5 w MAME](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Format kasety Sord w MAME](https://github.com/mamedev/mame/blob/master/src/lib/formats/sord_cas.cpp)
- [Opis FD-5 i geometrii nośnika](https://www.8bity.cz/files/Sord/Sord-Amstrad_602_1988_4.pdf#page=13)
- [Pomiary i opis połączeń SI-5](https://hardyboy.livedoor.blog/archives/cat_242269.html)
- [Model FD-5](../../../src/Emulation/WpfApp4.Emu.Machines.SordM5/SordFd5.cs) i [testy](../../../tests/Emulation/WpfApp4.Emu.Machines.SordM5.Tests/SordFd5Tests.cs)
