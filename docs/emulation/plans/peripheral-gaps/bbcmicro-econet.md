# Opcjonalny Econet BBC

## Cel i zakres

BbcMicroBus nie ma modelu ADLC ani sieci. Econet wymaga wyposażenia sieciowego i serwera lub drugiej stacji.

## Stan

Plan. Aktualizacja 2026-12-20.

## Ustalenia techniczne

Manual Acorn wskazuje 68B54 pod FEA0–FEA3. W b-em zbadać dekodowanie ADLC, stan RX/TX i przekazywanie IRQ. Potwierdzić adres stacji i źródło zegara.

## Zadania

Dodać model 68B54 i osobne opcjonalne rozszerzenie BBC. Zaprojektować wymianę ramek między instancjami, obsługę zegara i zapis stanu. Ujawnić stan i połączenie przez MCP.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

Dwie instancje wymieniają ramki; brak zegara, pełny bufor i IRQ mają poprawne statusy. Przetestować rozłączenie podczas transmisji.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://chrisacorns.computinghistory.org.uk/docs/Acorn/Manuals/Acorn_BBCSMOct85_Sec2.pdf)
- [b-em](https://github.com/stardot/b-em/tree/master/src)


