# Opcjonalny Econet BBC

## Cel i zakres

BbcMicroBus nie ma modelu ADLC ani sieci. Econet wymaga wyposażenia sieciowego i serwera lub drugiej stacji.

## Stan

Ekspansja `econet` udostępnia ADLC, identyfikator stacji, bramkę NMI i lokalną sieć współdzieloną przez instancje BBC. Włącza się ją w panelu lub przez `set_expansion`. Numery stacji są przydzielane automatycznie. Stan zawiera rejestry, FIFO i bieżące przesuwanie bitów.

## Ustalenia techniczne

Manual Acorn wskazuje 68B54 pod FEA0–FEA3. Odczyt FE18 zwraca numer stacji i blokuje NMI, a odczyt FE20 je włącza. MAME `src/devices/machine/mc6854.cpp` posłużył do porównania rejestrów, FIFO, IRQ i HDLC. Sieć przesyła bity z zegarem 200 kHz, z bit stuffing i CRC-16. Jednoczesne nadawanie zgłasza kolizję.

## Zadania

Pozostają testy z oryginalnym NFS i serwerem plików. Model obejmuje ramki 8-bitowe. Tryby rozszerzonych pól, testowe, priorytetyzacja statusu i pełna charakterystyka elektryczna wymagają dalszej pracy. Wspólny zegar postępuje według czasu wykonywanych instancji, więc pauzy i różne prędkości mogą powodować utratę danych w FIFO. Brak transportu między procesami i połączenia z fizycznym Econet.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

Dwie instancje wymieniają ramki; brak zegara, pełny bufor i IRQ mają poprawne statusy. Przetestować rozłączenie podczas transmisji.

Testy xUnit obejmują wymianę bitów między stacjami, CRC, brak zegara, kolizję, NMI oraz odtworzenie stanu. W działającej aplikacji sprawdzono włączenie Econet przez MCP i panel. Rozruch z NFS pozostaje do sprawdzenia.

## Źródła

- [Dokumentacja i kod referencyjny](https://chrisacorns.computinghistory.org.uk/docs/Acorn/Manuals/Acorn_BBCSMOct85_Sec2.pdf)
- [b-em](https://github.com/stardot/b-em/tree/master/src)
- [MAME MC6854](https://github.com/mamedev/mame/blob/master/src/devices/machine/mc6854.cpp)
- [Opis układu BBC i bramki NMI](https://www.retroisle.com/others/acornbbc/OriginalDocs/BBC%20Model%20A%20and%20B%20Service%20manual.pdf)


