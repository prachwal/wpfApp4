# pctest — testy peryferiów IBM PC, trybu chronionego 286/386 i FPU 387

## Uruchamianie testów 286

`build.sh` buduje `PMODE.EXE` i `PMODE2.EXE` przez Open Watcom WASM/WLINK.
Wyniki należy uruchomić w DOS na 5170 i sprawdzić odpowiednio `PM OK` i `PM2 OK`.
Oba programy zatrzymują CPU po wyświetleniu wyniku.

Do niezależnej próby CPU bez DOS można utworzyć nowy obraz rozruchowy
`python tools/dos/pctest/build_pm_boot.py PMODE.EXE -o pmode.img`.
Loader relokuje mały obraz MZ w stałym segmencie i obsługuje maksymalnie
17 sektorów programu. Ta próba nie sprawdza loadera DOS. Testy generatora
uruchamia `python -m unittest discover -s tools/dos/pctest -p test_pm_boot.py`.

Rozruch dyskietki sprawdza opcjonalnie
`python scripts/check-pc-at-5170-floppy-mcp.py --image PATH_TO_x86BOOT.img`.
Wymagany jest lokalny obraz `120m/x86BOOT.img` z
[FreeDOS 1.4 Floppy Edition](https://www.freedos.org/download/).
Skrypt sprawdza SHA256, kopiuje obraz i potwierdza start kernela i FreeCOM
przez osadzone MCP. BIOS 5170 musi być dostępny lokalnie. Instalator FreeDOS
może pojawić się po starcie. Obrazy i ROM-y pozostają poza repozytorium.

## Próba PMODE w DOS

Zbuduj programy przez `build.sh`. Skopiuj lokalny, dozwolony obraz HDD z DOS-em
do **nowego** pliku. Dodaj do kopii `PMODE.EXE` i `PMODE2.EXE` narzędziem
`python tools/dos/lib/hdd_add_tree.py COPY.img PMODE.EXE=PATH_TO_PMODE.EXE PMODE2.EXE=PATH_TO_PMODE2.EXE`.
W profilu `pc5170-ega` zamontuj kopię, uruchom DOS i wpisz jeden z programów.
Przez MCP `emulator_control` z akcją `debug_read_memory` odczytaj 32 bajty
od `$B8000`. Co drugi bajt powinien zaczynać się od `PM OK` lub `PM2 OK`.
Programy zatrzymują CPU, więc drugi program wymaga ponownego rozruchu.
Ta próba obejmuje loader DOS, podczas gdy obraz z `build_pm_boot.py` go pomija.

## Próba INT 13h napędów AT

Zbuduj program poleceniem `python tools/asm/assemble.py 8086 tools/dos/pctest/atdisk.asm -o ATDISK.COM`.
Dodaj go do kopii obrazu HDD z DOS-em. Uruchom DOS na 5170, włóż obraz
dyskietki z sektorem rozruchowym i wpisz `ATDISK`. Program odczytuje
sektor 0/0/1 obu napędów i sprawdza sygnaturę 55AAh. Oczekiwane komunikaty
to `INT13 HDD OK` oraz `INT13 FLOPPY OK`. Przy błędzie wyświetla kod BIOS-u
lub FF dla niezgodnej sygnatury.

## Próba przerwań AT

Zbuduj `python tools/asm/assemble.py 8086 tools/dos/pctest/atirq.asm -o ATIRQ.COM`.
Dodaj program do nowej kopii obrazu DOS i uruchom `ATIRQ` na 5170. Oczekiwane
komunikaty to `PIC OK`, `REFRESH OK`, `PIT OK`, `RTC OK`, `KBC OK`.
Program przywraca maski PIC i port 61h, ale zmienia konfigurację kanału 2 PIT.
Próba nie mierzy czasu sprzętowego i wymaga odizolowanej sesji DOS.

`A20TEST.EXE` sprawdza alias A20 i obecność XMS, `CMOSDUMP.EXE` odczytuje
CMOS z pominięciem rejestru C, a `KBCTEST.EXE` pokazuje stan 8042 i dostępność
klawisza bez jego pobierania. `XMSTEST.EXE` sprawdza alokację i transfer
XMS w obie strony. `ATBIOS.EXE` sprawdza INT 15h/87h i 88h, a `AT89.EXE`
przechodzi do trybu chronionego przez INT 15h/89h i zatrzymuje CPU po
wyświetleniu `PM89 OK` w pamięci wideo. Programy buduje ten sam `build.sh`.
Do próby XMS potrzebny jest lokalnie zainstalowany sterownik, np.
[FDXMS286](https://help.fdos.org/en/hhstndrd/base/fdxms286.htm).

## Próby A20 i ustawień CMOS na AT

Zbuduj `ATA20.COM` i `ATCMOS.COM` przy użyciu asemblera repozytorium.

```powershell
python tools/asm/assemble.py 8086 tools/dos/pctest/ata20.asm -o ATA20.COM
python tools/asm/assemble.py 8086 tools/dos/pctest/atcmos.asm -o ATCMOS.COM
```

`ATA20` wywołuje funkcje XMS 07h, 05h, 07h, 06h i 07h. Sprawdza włączenie
oraz przywrócenie początkowego stanu A20. Wymaga działającego sterownika XMS.
`ATCMOS` porównuje sumę rejestrów 10h–2Dh z 2Eh–2Fh i pamięć podstawową
z INT 12h. Pozostawia NMI włączone. Dodaj programy do kopii obrazu DOS
narzędziem `tools/dos/lib/hdd_add_tree.py` i uruchom je w profilu AT.
Oczekiwane komunikaty to `A20 OK` i `ATCMOS OK`.

Próba dyskietki PC DOS 3.30 przez MCP przyjmuje lokalny obraz pierwszej dyskietki
o SHA256 podanym w skrypcie. Opcja `--verify-write` włącza zapis napędu A
i sprawdza plik po ponownym zamontowaniu kopii.

```powershell
python scripts/check-pc-at-5170-floppy-mcp.py --system pc-dos-3.30 --image C:/path/IBM330_1.IMA --verify-write
```

## Pomiar bezczynności PC/AT

Ustaw `WPFAPP4_PC_AT_IDLE_HDD` na ścieżkę lokalnego obrazu HDD z DOS-em,
który dochodzi do `C:\>`. Test wymaga też lokalnych ROM-ów 5170 i EGA.
W konfiguracji Release uruchom
`dotnet test tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/WpfApp4.Emu.Machines.Pc.Tests.csproj -c Release --filter FullyQualifiedName~PcAtIdlePerformanceTests --logger "console;verbosity=detailed"`.
Test pracuje na kopii obrazu, wykonuje rozgrzewkę i pięć przebiegów po
3 miliony taktów. Log zawiera skróty BIOS/HDD, faktyczną liczbę taktów,
czas i alokacje w wątku. Bez lokalnych materiałów test jest pomijany.

Zbiór programów testowych DOS (C + Open Watcom `wcl`, assembler `wasm`) dla kart rozszerzeń PC oraz jąder CPU `80286` / `80386` / `80387`. Źródła znajdują się w repozytorium; binaria `.EXE` buduje się lokalnie w WSL ([`build.sh`](build.sh)).

---

## 1. Testy peryferiów i portów (C + `tools/dos/tui`, kod 8086 `-0 -ms`)

| Plik źródłowy | Wynik / cel na obrazie | Badany sprzęt i zasada działania |
|---|---|---|
| [`adlibtest.c`](adlibtest.c) | `ADLIBTEST.EXE` → `DEMOS/TEST/ADLIBTES.EXE` | **AdLib / OPL2 (`388h`/`389h`)**: wykrycie układu przez timer 1 (zapis z opóźnieniami `6` i `35` odczytów `388h`), następnie nuta A4 (`440 Hz`) na kanale 0 przez ~3 s i reset rejestrów `01h..F5h` (`ADLIB OK` / `ADLIB NOT FOUND`). |
| [`comtest.c`](comtest.c) | `COMTEST.EXE` → `DEMOS/TEST/COMTEST.EXE` | **COM1 UART 8250 (`3F8h`)**: ustawienie `1200 baud 8N1`, wewnętrzny loopback (`MCR` bit 4), test zwrotny oraz wysyłka `"HELLO FROM PC"` do hosta (`COM LOOP OK` / `COM TX OK`). |
| [`covoxtest.c`](covoxtest.c), [`covisr.asm`](covisr.asm) | `COVOXTEST.EXE` → `DEMOS/TEST/COVOXTES.EXE` | **Covox Speech Thing (`LPT1` dane `378h`)**: przeprogramowanie PIT na `7000..22050 Hz`; szybka procedura `INT 8` w asemblerze (`covisr.asm`, łańcuchowanie do BIOS co `18,2 Hz`) odtwarza 5 tablic po 256 próbek (sinus 440 Hz, trójkąt, prostokąt, szum, rampa) bez dotykania `379h`/`37Ah`. Tryb `/T` automatycznie testuje wszystkie 5 przebiegów (`COVOX TEST OK`). |
| [`gametest.c`](gametest.c) | `GAMETEST.EXE` → `DEMOS/TEST/GAMETEST.EXE` | **Port gier (`201h`)**: wyzwolenie monostabilnych timerów (`outp(0x201, 0)`), zliczanie czasu opadania osi `X1`/`Y1` oraz odczyt przycisków 1–4 (`B=xx X=xxxx Y=xxxx`). |
| [`lpttest.c`](lpttest.c) | `LPTTEST.EXE` → `DEMOS/TEST/LPTTEST.EXE` | **LPT1 (`378h`–`37Ah`)**: sprawdzenie linii `BUSY#` (bit 7 rejestru `379h`), wystawienie znaków na `378h` i wyzwolenie impulsu `STROBE` na `37Ah` (`0x0D` → `0x0C`). |
| [`mousetest.c`](mousetest.c) | `MOUSETEST.EXE` → `DEMOS/TEST/MOUSETES.EXE` | **Mysz szeregowa Microsoft (`COM1 3F8h`)**: `1200 baud 7N1`, podniesienie DTR/RTS, oczekiwanie na bajt identyfikacji `'M'` (`4Dh`) oraz do 3 pakietów ruchu po 3 bajty (`MOUSE ID=4D`, `MOUSE PKT`). |
| [`sbtest.c`](sbtest.c) | `SBTEST.EXE` → `DEMOS/TEST/SBTEST.EXE` | **Sound Blaster 2.0 (`220h`, `DMA 1`, `IRQ 7`)**: reset DSP (`226h`), odczyt wersji 2.01, alokacja bufora `4096 B` bez przekraczania granicy `64 KiB`, 8-bitowy transfer auto-init `22 222 Hz` z sinusem i oczekiwaniem na przerwania `IRQ 7` (`SB OK`). |

---

## 2. Testy trybu chronionego 80286 i 80386 / FPU 387 / DOS4GW

| Plik źródłowy | Wynik / cel na obrazie | Zakres weryfikacji |
|---|---|---|
| [`PMODE.ASM`](PMODE.ASM) | `PMODE.EXE` | **80286 Protected Mode**: włączenie A20 przez 8042, `LGDT`/`LIDT`, przejście `LMSW` w tryb chroniony, test pamięci powyżej 1 MiB oraz obsługa `#GP` po przekroczeniu limitu segmentu (`PM OK`). |
| [`PMODE2.ASM`](PMODE2.ASM) | `PMODE2.EXE` | **80286 Task Gate**: wywołanie drugiego zadania 286 przez bramkę zadania i powrót `IRET` przez `backlink` (`PM2 OK`). |
| [`R386.ASM`](R386.ASM) | `R386.EXE` → `DEMOS/TEST/R386.EXE` | **80386 Real Mode**: 32-bitowe rejestry i instrukcje 80386 w trybie rzeczywistym + wyjście `INT 21h` (używane też przez testy akceptacyjne `WpfApp4.Emu.Cpu.I80386.Tests`). |
| [`PM386.ASM`](PM386.ASM) | `PM386.EXE` → `DEMOS/TEST/PM386.EXE` | **80386 32-bit Protected Mode**: pamięć wysoka, powrót z wyjątków, zagnieżdżony `IRET` zadania. |
| [`PAGING.ASM`](PAGING.ASM) | `PAGING.EXE` → `DEMOS/TEST/PAGING.EXE` | **80386 Stronicowanie**: dwupoziomowe tablice stron, przemapowanie pamięci, wyjątek `#PF`, bity `A`/`D`. |
| [`V86.ASM`](V86.ASM) | `V86.EXE` → `DEMOS/TEST/V86.EXE` | **80386 Virtual 8086 Mode**: wejście przez `IRET`, powrót do monitora przez `INT`/IRQ, sprawdzenie `IOPL` i bitmapy I/O w `TSS`. |
| [`FPU387.ASM`](FPU387.ASM) | `FPU387.EXE` → `DEMOS/TEST/FPU387.EXE` | **80387 FPU**: funkcje trygonometryczne (`FSIN`/`FCOS`), reszta (`FPREM1`), zapis/odtworzenie stanu FPU. |
| [`DOS4GWRT.C`](DOS4GWRT.C) | `DOS4GWRT.EXE` | **32-bit DOS/4GW (`wcl386`)**: alokacja `4 MiB` płaskiej pamięci powyżej 1 MiB i weryfikacja wzorca `i ^ 0x38603860`. |
| [`build_emsrt.py`](build_emsrt.py) | `EMSRT.COM` (opcjonalnie, wymaga `keystone-engine`) | Generuje test zgodności sterownika EMS. |
| [`umbrt.asm`](umbrt.asm) | `UMBRT.COM` | Alokacja UMB, zapis i odczyt danych, zwolnienie bloku oraz przywrócenie ustawień DOS. |

Przebiegi XMS/EMS/UMB i DOS/4GW na 386 opisuje
[weryfikacja 7.10.2](../../../docs/emulation/plans/2026-12-23-i386-memory-dos4gw-verification.md).
