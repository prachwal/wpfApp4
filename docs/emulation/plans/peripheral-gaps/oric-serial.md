# Weryfikacja rozszerzenia szeregowego Oric

## Cel i zakres

OricBus ma opcjonalną Serial 6551 pod 031C–031F, IRQ łączone z VIA i Microdisc. Funkcjonalność podstawowa już istnieje.

## Stan

Plan. Aktualizacja 2026-12-20.

## Ustalenia techniczne

Oricutron dołącza 6551 i osobny Telestrat. Ustalić konkretną kartę dla Oric-1/Atmos, jej dekodowanie i konflikty z Microdisc; zgodność Telestrat nie gwarantuje zgodności karty.

## Zadania

Porównać rejestry data/status/command/control 6551 i kasowanie IRQ przy odczycie z kodem karty i Oricutron. Zmieniać tylko potwierdzone różnice. Zachować działanie serial_* w MCP.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.Oric`, a obsługa sesji w `src/Modules/WpfApp4.Modules.Oric`.

## Odbiór

Test rejestrów, pełna pętla zwrotna TX/RX, IRQ i współistnienie z Microdisc. Wskazać ograniczenia bez dokumentacji karty.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://github.com/pete-gordon/oricutron)
- [Oricutron](https://github.com/pete-gordon/oricutron)


