# Sord M5 — interfejs PI-5

## Stan

Plan, aktualizacja 2026-12-20.

## Zakres

PI-5 jest osobnym rozszerzeniem równoległym. Obecny port drukarki 0x40 i strobe 0x50 nie dowodzi emulacji PI-5.

## Pliki i implementacja

Obszar zmian: SordM5Bus.cs; Modules.SordM5.

MAME `m5.cpp` opisuje PPI FD-5 i mapowanie hosta 0x70–0x73. To połączenie nie potwierdza pełnej mapy PI-5. `SordFd5.HostRead` / `HostWrite` obsługują obecnie połączenie z napędem.

- [ ] Zdobyć schemat PI-5 i ustalić, czy to ta sama ścieżka PPI co FD-5. Zweryfikować funkcje PC0–PC7 i dekodowanie portów przed zmianą.
- [ ] W `SordM5Bus` wydzielić wybór potwierdzonego urządzenia i kierunki PPI; nie nakładać mapy na SI-5 0x60–0x6F.
- [ ] Testy `HostRead/HostWrite` dla STB, ACK, IBF i OBF oraz odczyt danych w obu kierunkach.

## Odbiór

- [ ] Test kierunku i ACK; równoległa transmisja i FD-5 z ROM-em; weryfikacja MCP.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)

