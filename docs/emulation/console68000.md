# Konsola Motorola 68000

## Cel i zakres

`console68000` jest edukacyjną maszyną tekstową do uruchamiania krótkich programów 68000 i sprawdzania rdzenia CPU w aplikacji. Ma profile 4, 8 i 16 MHz, 1 MiB RAM, 64 KiB generowanego w kodzie ROM-u, terminal 80×25 oraz wejście/wyjście przez rejestry MMIO. Nie wymaga zewnętrznych plików ROM.

## Stan

partial — konsola uruchamia się, obsługuje profile zegara, terminal, ładowanie binariów, migawki CPU/RAM/magistrali oraz komendy monitora D/G/M/?. D wypisuje 16 bajtów od `$001000`, G skacze pod `$001000`, a M zapisuje następny znak pod `$001000`; monitor nie parsuje adresów ani wartości hex. Rejestr sterowania przechowuje włączenie IRQ, ale konsola nie zgłasza jeszcze IRQ poziomu 1.

## Mapa pamięci

| Zakres | Funkcja |
|---|---|
| `$000000-$0FFFFF` | 1 MiB RAM |
| `$F00000-$F0FFFF` | ROM z małym monitorem |
| `$FF0000` | zapis bajtu wypisuje znak |
| `$FF0002` | odczyt: bit 0 oznacza znak w kolejce |
| `$FF0004` | odczyt pobiera następny znak |
| `$FF0006` | bit 0 steruje zgłoszeniem IRQ poziomu 1 |

MC68000 pobiera początkowy SSP i PC z adresów 0 i 4. Ponieważ ROM ma mapę pod `$F00000`, przy starcie i resecie jego pierwsze osiem bajtów jest kopiowane do RAM pod 0. PC wskazuje `$F00008`, czyli początek kodu ROM. Wektorami wyjątków innymi niż reset nie jest jeszcze skonfigurowany kod obsługi.

Firmware wypisuje `68000> ` i obsługuje `D`, `G`, `M` oraz `?` jako kod maszynowy 68000. Komendy pracują na stałym adresie `$001000`; parser adresów i zapisu wartości hex pozostaje poza zakresem. Rejestr `$FF0006` zachowuje bit włączenia IRQ, ale jeszcze nie generuje przerwania. Obecny wspólny kontrakt debuggera przyjmuje adres 16-bitowy, więc widok debuggera nie adresuje całej przestrzeni 24-bitowej.

Surowe pliki `.bin` można wczytać pod wskazany adres RAM (domyślnie `$001000`). Pliki pozostają poza repozytorium.

## MCP

Maszyna jest dodawana, uruchamiana i obserwowana przez standardowe `machines_control`, `emulator_control` oraz debugger MCP.

## Powiązane materiały

- [Roadmap maszyn](machines-roadmap.md)
- [Plan implementacji](plans/m68000/01-console68000.md)
