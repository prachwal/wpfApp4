# SVI — karta 80 kolumn

## Stan

Dodano opcjonalną kartę SV-806, osobne wyjście obrazu i wybór monitora w sesji oraz MCP. ROM znaków można wczytać w panelu SVI lub umieścić w `roms/svi/svi806.rom`. Wymagany rozmiar wynosi 4096 bajtów.

## Sprzęt

Schemat wskazuje kontroler 6845 i pamięć znaków 4 KB. Implementacja blueMSX mapuje rejestr wyboru pod portem `50`, dane pod `51` i wybór banku VRAM pod `58`. Bank 1 udostępnia 2 KB pod `F000–F7FF`. Obraz powstaje z pamięci znaków i rejestrów CRTC.

## Weryfikacja

Testy SVI sprawdzają mapowanie portów i VRAM, pozycję znaków, przełączanie wyjścia i odtwarzanie stanu. Uruchomienie oryginalnego oprogramowania karty wymaga zgodnego ROM-u znaków i programu obsługi. Bez tego obrazu odbiór z oryginalnym oprogramowaniem pozostaje otwarty.

## Źródła

- [Schemat SV-806](https://hansotten.file-hunter.com/uploads/files/STM-I_SVI806.pdf)
- [Mapowanie blueMSX](https://github.com/ducasp/blueMSX/blob/master/Src/Memory/romMapperSvi80Col.c)
- [Dokumentacja użytkownika](https://download.file-hunter.com/Magazines/EN/SVI%20%26%20MSX%20Australasian%20Users%20Group/SAUG.3.03.pdf#page=11)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)
