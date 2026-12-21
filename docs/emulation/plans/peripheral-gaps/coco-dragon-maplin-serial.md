# Dragon 32 — adapter Maplin RS-232

## Stan

Opcjonalny adapter Maplin SCIA udostępnia MC6850 pod `C000/C001`. Instrukcja opisuje port statusu i sterowania pod `C000` oraz danych pod `C001`. Zegar 4,8 kHz daje 300 bodów przy podziale przez 16. Adapter zajmuje gniazdo kartridża, więc wyklucza DragonDOS i kartridż ROM.

## Odbiór

- [x] Udostępnić rozszerzenie `dragon-maplin-rs232` i wspólny port szeregowy MCP.
- [x] Sprawdzić transmisję CPU w obu kierunkach i odtworzenie podczas ramki.
- [x] Sprawdzić w MCP wysłanie `Z` i odbiór `A` przez BASIC. Skrypt `python scripts/check-dragon-maplin-mcp.py` korzysta z lokalnego ROM-u Dragon.

Model zgłasza błędy parzystości, ramki i przepełnienia w statusie MC6850. Testy obejmują kasowanie flag i odtworzenie stanu. Połączenie linii przerwania wymaga dalszego potwierdzenia na schemacie lub urządzeniu.

## Źródło

- [Maplin, wrzesień 1983, opis adaptera i rejestrów](https://www.worldradiohistory.com/UK/Mapelin/Maplin%20Electronics%201983-09.pdf#page=58)
- [Motorola MC6850, opis flag statusu](https://www.sprow.co.uk/bbc/hardware/extraserial/6850datasheet.pdf#page=8)
