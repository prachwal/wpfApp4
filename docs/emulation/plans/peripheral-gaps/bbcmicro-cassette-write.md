# Zapis kasety BBC

## Stan

Zapis UEF i WAV jest dostępny w sesji. Zapis UEF zachowuje bajty ACIA i czas nośnej. Panel domyślnie zapisuje plik `.uef`, a MCP udostępnia operację `tape_save` ze ścieżką pliku.

## Implementacja

Serial ULA pod FE10 wybiera kasetę lub RS-423 i steruje silnikiem. ACIA pod FE08/FE09 udostępnia stan TDRE i przerwanie nadawania. Rejestrator dopisuje dane tylko przy włączonym silniku i wybranej kasecie. UEF zawiera nośną 0110, dane 0100 lub 0104 oraz zmianę szybkości 0117. Migawka zachowuje bufor i stan nadajnika.

## Weryfikacja

Testy xUnit obejmują zapis i odczyt przez `BbcUefTape`, nośną, szybkość, format ramki, zatrzymany silnik, RS-423 i odtworzenie migawki. Lokalny test z MOS i BASIC uruchomił `*SAVE TEST 3000 3004`, zapisał UEF, wyzerował RAM i wykonał `*LOAD TEST 3000`. RAM zawierał ponownie `11 22 33 44`, a MOS zaakceptował CRC.

## Źródła

- [Procedury kasety MOS](https://tobylobster.github.io/mos/mos/S-s19.html)
- [Konfiguracja ACIA w MOS](https://tobylobster.github.io/mos/mos/S-s21.html)
- [b-em — obsługa UEF](https://github.com/stardot/b-em/blob/master/src/uef.c)
- [jsbeeb — obsługa UEF](https://github.com/mattgodbolt/jsbeeb/blob/master/src/tapes.js)
