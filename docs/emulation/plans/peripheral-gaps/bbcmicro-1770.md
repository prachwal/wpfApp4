# Zgodność WD1770 BBC

## Cel i zakres

BbcMicroBus ma Wd1793 z mapą FE84–FE87 i zatrzaskiem FE80. To przybliżenie wariantu 1770; podstawowy odczyt działa.

## Stan

Plan. Aktualizacja 2026-12-20.

## Ustalenia techniczne

Manual Acorn rozróżnia wariant 8271 i 1770. W b-em porównać bity zatrzasku FE80, sterowanie NMI i wybór gęstości. Klony mogą mieć inne mapowanie.

## Zadania

Porównać Wd1793.In/Out z komendami WD1770, status motor/ready i reset. Dodać jedynie brakujące zachowania dla wybranego wariantu, sprawdzić FM/MFM i ROM DFS/ADFS.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

Test statusu po seek i force interrupt, odczyt i zapis FM/MFM, start DFS 1770 i ADFS na zgodnych ROM.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://chrisacorns.computinghistory.org.uk/docs/Acorn/Manuals/Acorn_BBCSMOct85_Sec2.pdf)
- [b-em](https://github.com/stardot/b-em/tree/master/src)


