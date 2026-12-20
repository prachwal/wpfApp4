# Zapis dyskietek BBC

## Cel i zakres

BbcMicroBus używa Wd1793, sesja montuje SSD/DSD tylko do odczytu. Wd1793 i IDiskImage są wspólne z innymi maszynami.

## Stan

Wdrożono zapis obrazów RAW SSD/DSD przez istniejący kontroler i ochronę konfliktów pliku. Zapis następuje po kompletnym sektorze. Test ROM DFS i fizyczne warianty geometrii pozostają do weryfikacji.

## Ustalenia techniczne

Wariant 1770: FE84–FE87 to status/command, track, sector, data, FE80 to zatrzask sterowania. Polecenia write sector wymagają DRQ i NMI zgodnego z mapowaniem wybranej płyty.

## Zadania

W sesji BbcMicroEmulatorSession otwierać zapisywalny obraz z buforem i ochroną przed konfliktem. Zweryfikować geometrię SSD/DSD i commit przy zapisie/wysunięciu. Zachować niedokończony transfer w stanie.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

Program CPU zapisuje sektor i czyta go ponownie. Zweryfikować ochronę zapisu, konflikt pliku i ponowne montowanie.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://github.com/stardot/b-em/tree/master/src)
- [b-em](https://github.com/stardot/b-em/tree/master/src)


