# Sord M5 — odbiór rozruchu FD-5

## Stan

Plan, aktualizacja 2026-12-20.

## Zakres

FD-5 ma osobny Z80, µPD765, PPI 8255 i ROM; 160/320 KiB. Porty CPU FD-5 0x00/01 FDC, 0x40 silnik, 0x50 TC.

## Pliki i implementacja

Obszar zmian: SordFd5.cs; SordFd5DiskImage.cs.

MAME `fd5_data_r/w` wystawia impulsy ACK na PC6 i STB na PC4. `ppi_pc_r` przestawia bity danych komunikacyjnych FD-5. MAME sygnalizuje obejście ROM i niedokończoną emulację FD-5.

- [ ] Porównać `SordFd5.HostRead`, `HostWrite`, `ReadStatus` i `In/Out` z mapą bitów MAME; zweryfikować NMI i polaryzację STB/ACK.
- [ ] Z lokalnym `fd5.rom` prześledzić reset, komunikację PPI oraz komendy µPD765. Skorygować tylko rozbieżności potwierdzone śladem.
- [ ] Rozruch 160 i 320 KiB, odczyt katalogu i pliku; zapis sektora, zapis obrazu i ponowny odczyt. W MCP sprawdzić też restore podczas transferu.

## Odbiór

- [ ] Rozruch i odczyt katalogu, zapis pliku oraz ponowne zamontowanie obrazu; zapisać wyniki MCP.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)

