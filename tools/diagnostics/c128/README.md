# Pomiar gotowości VDC w C128

Zbuduj program poleceniem `python tools/diagnostics/c128/build.py vdc-ready.prg`.
Wczytaj PRG w trybie natywnym C128 i uruchom przez `RUN`. Program przełącza
8502 na 1 MHz na czas pomiaru i przywraca poprzednią prędkość. Każda z 33 cyfr
odpowiada kolejnemu opóźnieniu od 0 do 32 instrukcji NOP, po 2 cykle każda.
`1` oznacza ustawiony bit gotowości, `0` oznacza zajęty VDC. Odczyt rejestru
statusu następuje po skoku pośrednim i dodatkowych NOP. Skok i odczyt również
zużywają cykle.

Zapisz wynik wraz z wersją VDC, trybem PAL/NTSC i ustawieniami obrazu. Powtórz
pomiar przy włączonym i wyłączonym obrazie 80-kolumnowym. Program zmienia R19
i pozostawia go na zero. Uruchom go po zapisaniu pracy w BASIC-u.

Pomiar dotyczy zapisu R19.

## Bloki VRAM

Uruchom `python tools/diagnostics/c128/build.py --block vdc-block-ready.prg`.
Po wczytaniu i `RUN` program wypisuje 32 liczby szesnastkowe. Pierwsze 16
dotyczy wypełniania, kolejne 16 kopiowania. Kolejność długości wynosi
1, 4, 7, 8, 9, 15, 16, 17, 23, 24, 25, 31, 32, 64, 128 i 256 bajtów.
Próby wokół 8, 16 i 24 bajtów pozwalają sprawdzić granice bloków opisane
w [zgłoszeniu VICE](https://sourceforge.net/p/vice-emu/bugs/2049/).
Liczba oznacza liczbę dodatkowych
instrukcji NOP przed pierwszym odczytem gotowości. Każdy NOP trwa 2 cykle CPU.
Skok po zapisie i odczyt statusu też zajmują cykle. `A1` oznacza przekroczenie
zakresu pomiaru. Powtórz pomiar przy różnych ustawieniach obrazu i zapisz
wersję VDC oraz PAL/NTSC. Program zmienia rejestry i obszary VRAM w okolicy
`$2800` i `$3000`. Przed uruchomieniem zapisz pracę i przygotuj reset C128.

Test `BlockReadyProbeRunsOnTheEmulatedVdc` uruchamia złożony PRG w emulatorze.
Wskaż jego ścieżkę w `WPFAPP_C128_BLOCK_PROBE`. Test wymaga lokalnych ROM-ów
C128 i C64. Sprawdza zakończenie programu i wzrost czasu gotowości dla bloków.

Wyniki należy zebrać na fizycznym C128 przed kalibracją modelu. Problem opisano
również w [zgłoszeniu VICE](https://sourceforge.net/p/vice-emu/bugs/2049/).

## Liczniki adresów blokowych

`python tools/diagnostics/c128/build.py --count vdc-block-count.prg`

Uruchom PRG przez `RUN` w trybie C128. Każda ośmiocyfrowa grupa zawiera
R18/R19 (adres docelowy) i R32/R33 (adres źródłowy) po operacji.
Pierwsze osiem grup dotyczy wypełniania, kolejne kopiowania. Wartości R30
to kolejno 0, 1, 7, 8, 9, 15, 16 i 255. Zapisz wynik z wersją VDC.
Program nadpisuje fragmenty VRAM i przywraca R24 oraz prędkość CPU.

Test `BlockCountProbeReportsUpdatedAddresses` uruchamia program w emulatorze
po ustawieniu `WPFAPP_C128_COUNT_PROBE` na ścieżkę PRG. Pomiar na fizycznym
VDC jest potrzebny do rozstrzygnięcia rozbieżnych opisów licznika w
[instrukcji Commodore](https://www.pagetable.com/docs/Commodore%20128%20Programmer%27s%20Reference%20Guide.pdf).

## Odczyt i zapis VRAM

`python tools/diagnostics/c128/build.py --access vdc-access.prg`

Uruchom przez `RUN` w trybie C128. Program zapisuje cztery bajty od
`$2FFE`, ustawia adres ponownie i odczytuje cztery bajty. Każda grupa
ośmiu cyfr szesnastkowych zawiera bajt danych, status VDC oraz R18/R19
po operacji. Pierwsze cztery grupy dotyczą zapisów, kolejne odczytów.
Status jest pobierany po powrocie z procedury dostępu, co dodaje 6 cykli
CPU od zakończenia instrukcji dostępu. Zapisz wynik wraz z wersją VDC,
PAL/NTSC i ustawieniami obrazu. Program przywraca adres aktualizacji i
prędkość CPU, lecz nadpisuje wskazany obszar VRAM. Zapisz pracę przed próbą.

Test `AccessProbeReportsSequentialVramAddresses` uruchamia PRG z ROM-ami
po ustawieniu `WPFAPP_C128_ACCESS_PROBE` na jego ścieżkę. Sprawdza dane
i przejście adresu przez granicę strony w emulatorze.
