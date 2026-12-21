# Kontroler 8271 BBC

## Cel i zakres

BbcMicroBus zawiera Wd1793. Wczesny Acorn DFS używa 8271, który wymaga osobnego wariantu sprzętu. Model 8271 istnieje w projekcie Atom.

## Stan

Profil `bbc-b-8271` udostępnia kontroler 8271 pod FE80–FE9F, z rejestrami dekodowanymi przez trzy dolne bity. Kontroler współdzieli rdzeń z Atomem. Test CPU odczytuje sektor 256 B przez NMI. Rozruch rzeczywistego DFS wymaga lokalnego `roms/bbcmicro/dfs8271.rom`.

## Ustalenia techniczne

Manual Acorn podaje FE80–FE84 dla 8271. Dekodowanie statusu, wyniku i danych oraz wybór strony przez rejestr specjalny 0x23 porównano z b-em. Obrazy sektorowe nie przechowują błędów CRC ani znaczników usuniętych danych.

## Zadania

Wydzielić dostęp do rejestrów 8271 z modelu Atom bez zależności od magistrali Atom. Wybrać kontroler w konfiguracji BBC, rozdzielić dekodowanie, IRQ/DRQ i zapis stanu. Sprawdzić wymogi ROM DFS.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

Test parametrów i wyniku 8271, odczyt sektora 256 B przez CPU z NMI, DFS 8271 boot z lokalnego ROM i dysku.

Testy xUnit obejmują odczyt przez CPU/NMI i wybór drugiej strony. Rozruch z rzeczywistym ROM-em DFS wymaga lokalnego obrazu.

## Źródła

- [Dokumentacja i kod referencyjny](https://chrisacorns.computinghistory.org.uk/docs/Acorn/Manuals/Acorn_BBCSMOct85_Sec2.pdf)
- [b-em](https://github.com/stardot/b-em/tree/master/src)


