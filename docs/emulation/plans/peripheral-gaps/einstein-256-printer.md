# Einstein 256 — wariant drukarki

## Stan

Mapowanie i transmisja Centronics zaimplementowane oraz sprawdzone lokalnymi testami magistrali i programu Z80. Profil TC-01 nadal korzysta z PIO.

## Implementacja

W modelu 256 układ PIO zastąpiono bezpośrednimi portami. Zgodnie z [MAME](https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp) port 0x30 zapisuje dolny półbajt danych i poziom STROBE w bicie 4, a 0x32 zapisuje górny półbajt. Odczyty tych portów udostępniają także wejścia joysticków i sygnały drukarki. BUSY i ACK są dostępne w bitach 5 i 6 portu 0x32, a BUSY w bicie 2 portu 0x20. Port 0x31 steruje przerwaniami portu A, których MAME nie wykorzystuje do drukowania.

Zbocze opadające STROBE rozpoczyna transfer. Sekwencja BUSY/ACK odwzorowuje czasy [drukarki Centronics MAME](https://github.com/mamedev/mame/blob/master/src/devices/bus/centronics/printer.cpp). Stan półbajtów, STROBE i trwającego transferu jest zapisywany w migawce. Brak podłączonej drukarki blokuje transfer.

Panel drukarki i istniejące narzędzia MCP korzystają z tego samego odbiornika bajtów w obu profilach. Testy obejmują składanie półbajtów, sygnały, migawki, wejścia joysticków i program Z80 odczytujący BUSY. Osobna weryfikacja wydruku przez MCP wymaga uruchomionej aplikacji.

## Źródła

- [MAME — mapa Einstein](https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp)
- [MAME — drukarka Centronics](https://github.com/mamedev/mame/blob/master/src/devices/bus/centronics/printer.cpp)
- [Instrukcja techniczna TC-01](https://markfixesstuff.com/wp-content/uploads/2026/11/Tatung_Einstein_TC-01_Hardware_Manual.pdf)
