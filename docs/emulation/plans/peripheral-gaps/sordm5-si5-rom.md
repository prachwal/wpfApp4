# Sord M5 — oprogramowanie SI-5

## Stan

Plan, aktualizacja 2026-12-20.

## Zakres

SI-5 używa 8251, porty 0x60/0x61 i CTC. ROM terminala pozostaje niepotwierdzony.

## Pliki i implementacja

Obszar zmian: SordSi5.cs; SordM5Bus.cs; Modules.SordM5.

MAME `m5.cpp` wymienia SI-5 jako 8251 i ROM wśród TODO. `SordSi5.WriteControl` obsługuje inicjalizację trybu i komendy; `Advance` liczy takty CTC. Sam driver nie potwierdza mapy ROM.

- [ ] Pozyskać schemat i zrzut SI-5, ustalić rozmiar, dekoder wyboru oraz sposób bankowania ROM.
- [ ] W `SordM5Bus` i sesji modułu dodać mapowanie wyłącznie po potwierdzeniu. Rozszerzyć snapshot o wybór ROM, jeśli jest przełączany.
- [ ] Testować odczyty granic mapy, niezależność RAM i portów 0x60/61. Uruchomić terminal i pętlę TX/RX przez MCP.

## Odbiór

- [ ] Uruchomienie terminala z lokalnego ROM-u; pętla zwrotna TX/RX i stan rozszerzenia przez MCP.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)

