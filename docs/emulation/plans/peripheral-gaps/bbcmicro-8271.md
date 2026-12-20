# Kontroler 8271 BBC

## Cel i zakres

BbcMicroBus zawiera Wd1793. Wczesny Acorn DFS używa 8271, który wymaga osobnego wariantu sprzętu. Model 8271 istnieje w projekcie Atom.

## Stan

Plan. Aktualizacja 2026-12-20.

## Ustalenia techniczne

Manual Acorn podaje FE80–FE84 dla 8271. Sprawdzić w b-em dekodowanie command/status, parameter, result, data i reakcje NMI; mapowanie Atom różni się.

## Zadania

Wydzielić dostęp do rejestrów 8271 z modelu Atom bez zależności od magistrali Atom. Wybrać kontroler w konfiguracji BBC, rozdzielić dekodowanie, IRQ/DRQ i zapis stanu. Sprawdzić wymogi ROM DFS.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

Test parametrów i wyniku 8271, odczyt sektora 256 B przez CPU z NMI, DFS 8271 boot z lokalnego ROM i dysku.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://chrisacorns.computinghistory.org.uk/docs/Acorn/Manuals/Acorn_BBCSMOct85_Sec2.pdf)
- [b-em](https://github.com/stardot/b-em/tree/master/src)


