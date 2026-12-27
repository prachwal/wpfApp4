# Sord M5

## Cel i zakres

Karta modułu `WpfApp4.Modules.SordM5` obejmuje profile `sordm5` i `sordm5-32k`.

## Stan

Obowiązuje. Opcjonalny SI-5 udostępnia port szeregowy przez 8251.

## Sprzęt i nośniki

- Z80 pracuje przy 3,579545 MHz. VDP TMS9918A i PSG SN76489 obsługują obraz i dźwięk.
- Port joysticków `0x37` i jego lustro `0x3F` udostępniają kierunki obu kontrolerów. Bity 0–3 i 4–7 odpowiadają kolejno prawo, góra, lewo, dół. Osobne przyciski kontrolera wymagają dalszej weryfikacji sposobu odczytu. [Mapa MAME](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp).
- Dekoder portów CTC, VDP, PSG, klawiatury i Centronics uwzględnia lustra adresów. Testy obejmują kierunki obu kontrolerów oraz lustra drukarki i SI-5.
- Model podstawowy ma 4 KB RAM pod `0x7000–0x7FFF`. Profil 32 KB udostępnia dodatkowe `0x8000–0xFFFF`.
- Kaseta CAS z nagłówkiem `SORDM5` jest odtwarzana jako przebieg modulowany. Bit 0 odczytu portu `0x50` udostępnia wejście kasety, a bit 1 zapisu steruje silnikiem. Stan kasety zachowuje pozycję i poziom sygnału.
  - Bit 7 odczytu `0x50` odpowiada klawiszowi RESET. Klawisz Escape udostępnia to wejście zgodnie z mapowaniem MAME.
  - Klawisze OEM odpowiadają pozycjom w macierzy MAME, w tym polom `35h` i `36h`. Alt+OemPipe udostępnia pozycję backslash/¥ z `35h`. Delete i Backspace wysyłają CTRL+H i cofają znak w BASIC zgodnie z [instrukcją M5](https://www.manualslib.com/manual/1934230/Sord-M5.html?page=12). CTRL+X pozostaje dostępne do kasowania tekstu do końca wiersza.
  - Każdy bit CAS jest jednym okresem 1575 lub 3150 Hz. Test z lokalnym MONITOR ROM ładuje i wykonuje wygenerowany program; CTC jest zachowywany również bez SI-5. Start bez kartridża odpowiada wariantowi z obejściem blokady złącza opisanemu w MAME.
- Centronics przyjmuje dane przez zapis `0x40`. Bit 0 zapisu `0x50` steruje strobe, a bit 1 odczytu `0x50` udostępnia READY drukarki. Wydruk odbiera `PrinterHost`. Profil Sord PT-5 udostępnia przybliżony podgląd tekstu i kolumn ESC K z BASIC-F. Mechanizm i czasowanie BUSY pozostają niezweryfikowane.
- SI-5 udostępnia dane i sterowanie 8251 na portach `0x60/0x61`, z lustrami do `0x6F`. CTC 2 dostarcza zegar, a odwrócone RxRDY trafia do CTC 0 przez EXINT. Rozszerzenie włącza się w panelu maszyny lub przez MCP.
- Opcjonalny lokalny `roms/sordm5/si5.rom` ma 8 KiB i po włączeniu SI-5 zajmuje `0x2000–0x3FFF`. Model odpowiada ustawieniu zwory na ROM1. Kartridż i ten ROM nie mogą jednocześnie zajmować tego obszaru. Bez pliku SI-5 działa jako interfejs szeregowy.
- FD-5 zawiera osobny Z80 4 MHz, ROM 16 KB, PPI 8255 i µPD765. Lokalny `roms/sordm5/fd5.rom` podłącza płytę przy tworzeniu maszyny. PPI jest dostępny dla M5 na portach `0x70–0x73`. Procesor FD-5 używa portów `0x00/0x01` dla FDC, `0x10/0x20/0x30` dla komunikacji, `0x40` dla silnika i `0x50` dla TC.
- Napęd przyjmuje obrazy 160 lub 320 KiB, 40 ścieżek i 16 sektorów po 256 bajtów na stronę. W obrazie 320 KiB głowice występują kolejno w obrębie cylindra. Zmiany pozostają w pamięci do zapisu obrazu.

## Ograniczenia

Nagrywanie kasety przechwytuje MIC portu `0x50` podczas pracy silnika i eksportuje PCM WAV. PCM WAV można też zamontować. Model SI-5 przesyła bajty w trybie asynchronicznym. Obraz M5 Terminal można zamontować jako kartridż i włączyć SI-5. Odbiór z oryginalnym terminalem i mapowanie ROM na fizycznej karcie pozostają niepotwierdzone. Oryginalny ROM FD-5 konfiguruje µPD765 i wymienia dane z BASIC-F przez PI-5. Rozruch programu dyskowego wymaga osobnego odbioru. Obrazy sektorowe nie zachowują fizycznych danych ścieżek i CRC.

## MCP

`emulator_media` udostępnia montowanie, wysuwanie i zapis dysku oraz sterowanie kasetą. `emulator_control` obsługuje stan maszyny. Dostępność napędu zależy od lokalnego ROM FD-5.

Skrypt `scripts/check-sord-fd5-mcp.py` sprawdza odtworzenie podczas odczytu. Wariant `--phase write` sprawdza odtworzenie podczas zapisu. Oba używają ROM-u diagnostycznego.

`python scripts/check-sord-joystick-mcp.py` sprawdza kierunki obu joysticków przez odczyt portów `37h` i `3Fh` z programu Z80.

`python scripts/check-sord-si5-mcp.py --board-rom` sprawdza mapowanie diagnostycznego ROM-u i transmisję SI-5. Skrypt nie nadpisuje istniejącego `si5.rom`.

Rozszerzenie `si-5` włącza `set_expansion`. Po włączeniu panel szeregowy udostępnia urządzenia obsługiwane przez `serial_attach`.

## Źródła

- [Mapowanie M5 i FD-5 w MAME](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Format kasety Sord w MAME](https://github.com/mamedev/mame/blob/master/src/lib/formats/sord_cas.cpp)
- [Opis FD-5 i geometrii nośnika](https://www.8bity.cz/files/Sord/Sord-Amstrad_602_1988_4.pdf#page=13)
- [Pomiary i opis połączeń SI-5](https://hardyboy.livedoor.blog/archives/cat_242269.html)
- [Model FD-5](../../../src/Emulation/WpfApp4.Emu.Machines.SordM5/SordFd5.cs) i [testy](../../../tests/Emulation/WpfApp4.Emu.Machines.SordM5.Tests/SordFd5Tests.cs)
Kartridże BASIC-G i BASIC-F mają dodatkowe 4 KiB RAM pod `8000–8FFF`. Emulator rozpoznaje standardowe obrazy po SHA-1 z [katalogu MAME](https://github.com/mamedev/mame/blob/master/hash/m5_cart.xml). Pozostałe kartridże zachowują własną mapę ROM. Zawartość RAM jest zapisywana w stanie maszyny.
