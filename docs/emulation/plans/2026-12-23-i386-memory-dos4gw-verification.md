# 386 — XMS, EMS, UMB i DOS/4GW

## Zakres 7.10.2

Próby wykonano przez osadzone MCP na bieżącym buildzie Debug z profilem
`generic-pc-386`. Każdy przebieg używał nowej kopii lokalnego HDD. Odczytane
po zatrzymaniu i odmontowaniu pliki wynikowe pochodziły z FAT kopii. SHA-256
obu źródeł pozostały niezmienione. ROM-y, systemy i środowisko DOS/4GW nie
zostały dodane do repozytorium.

| Próba | Wynik |
|---|---|
| FreeDOS 2043, HIMEMX 3.39, JEMM386 5.86 | Rozruch do `C:\>`. Domyślny JEMM zgłosił brak ramki EMS. MEM wykazał 639 KiB conventional, 0 KiB upper i 15 360 KiB XMS (15 037 KiB wolne). XMS i DOS/4GW przeszły. Próby EMS/UMB nie przeszły. |
| FreeDOS z wymuszonym zakresem JEMM | `I=D000-EFFF FRAME=D800` na kopii. MEM wykazał 64 KiB upper (63 KiB wolne), 15 360 KiB XMS (14 973 KiB wolne) i 15 941 632 B EMS (15 351 808 B wolne). XMS, EMS, UMB i DOS/4GW przeszły. |
| MS-DOS 6.22, HIMEM 3.07, EMM386 4.44 | Lokalny obraz `win311-hdd-60mb.img` zwrócił `VER: MS-DOS Version 6.22`. Domyślne `RAM` nie ustawiło ramki EMS. Na kopii z `RAM I=D000-EFFF FRAME=D800` EMM386 zgłosił ramkę D800h i aktywację. MEM wykazał 640 KiB conventional, 124 KiB upper (60 KiB wolne), 15 360 KiB XMS (14 832 KiB wolne) i 640 KiB EMS (256 KiB wolne). XMS, EMS, UMB i DOS/4GW przeszły. MEM pochodził z FreeDOS i działał pod MS-DOS. |

`XMSTEST` alokuje 1 KiB XMS, przenosi i sprawdza 4 B w obie strony oraz
zwalnia uchwyt. `EMSRT` przydziela dwie strony 16 KiB, mapuje je kolejno
do tej samej ramki, sprawdza różne wzorce na początku i końcu, odmapowuje
i zwalnia uchwyt. `UMBRT` przydziela 256 B wyłącznie w UMB, zapisuje i
odczytuje słowa na obu końcach, zwalnia blok i przywraca strategię oraz
stan połączenia UMB. `DOS4GWRT` uruchamia rzeczywisty extender DOS/4GW,
alokuje 4 MiB, zapisuje i weryfikuje wzorzec oraz zwalnia pamięć.
Wyniki poprawnych prób to `XMS OK`, `EMSRT PASS: page map and data OK`,
`UMBRT PASS: OK` i `DOS4GW PASS: 4194304 bytes`.

## Odtworzenie

Wymagany jest lokalny legalnie używany obraz startowy, BIOS/VGA profilu
386, wolny port MCP 51923 oraz Open Watcom z runtime DOS/4GW. Nie należy
publikować obrazów ani plików systemowych. Zbuduj `XMSTEST.EXE` i
`DOS4GWRT.EXE` przez [build.sh](../../../tools/dos/pctest/build.sh).
Zbuduj `UMBRT.COM` poleceniem

```powershell
python tools/asm/assemble.py 8086 tools/dos/pctest/umbrt.asm -o UMBRT.COM
```

Generator [EMSRT](../../../tools/dos/pctest/build_emsrt.py) wymaga
`requirements-emsrt.txt`; uruchom go z kopii skryptu w katalogu roboczym,
ponieważ zapisuje `EMSRT.COM` obok siebie. Skopiuj obraz do nowego pliku.
Dodaj do kopii `DOS4GW.EXE` z lokalnej instalacji Open Watcom oraz cztery
programy narzędziem [hdd_add_tree.py](../../../tools/dos/lib/hdd_add_tree.py).
Nie nadpisuj obrazu źródłowego.

Na kopii ustaw `CONFIG.SYS` zgodnie z używanym DOS-em. Dla FreeDOS do
oryginalnego wpisu `DEVICE=C:\FREEDOS\BIN\JEMM386.EXE` dopisz
`I=D000-EFFF FRAME=D800`. Dla MS-DOS próba używała poniższych wpisów
oraz `AUTOEXEC.BAT` ustawiającego `PATH=C:\FREEDOS\BIN` dla MEM.

```text
DEVICE=C:\WINDOWS\HIMEM.SYS
DEVICE=C:\WINDOWS\EMM386.EXE RAM I=D000-EFFF FRAME=D800
DOS=HIGH,UMB
FILES=30
BUFFERS=10
```

W MCP załaduj `generic-pc-386` przez `machine_configure`, ustaw
`hd0` na kopię, zastosuj konfigurację i uruchom maszynę. Po promptcie
wykonaj kolejno `VER`, `MEM /C`, `XMSTEST`, `EMSRT`, `UMBRT`,
`DOS4GWRT`. Sprawdź komunikaty i wracający prompt. Zakresy I/FRAME
dotyczą tej konfiguracji emulatora i mogą kolidować z innymi ROM-ami.
Znaczenie opcji opisują [JEMM](https://github.com/FDOS/emm386/blob/master/Readme.txt)
i [pomoc MS-DOS EMM386](https://www.infania.net/misc/dos622help/emm386.exe.html).

## Pochodzenie i ograniczenia

- FreeDOS HDD SHA-256 `63517b235e2da0df7b79d0ed3b33bb40f0a80557ec8f7f1b37a945b235b9960a`.
- Lokalny HDD MS-DOS SHA-256 `20b171d4b47db6b15b88bf9a7236acff78a5244a878955fd27d4717256c27193`.
  Obraz już istniał lokalnie. Jego pochodzenie i licencja nie są udokumentowane.
- Runtime z lokalnego instalatora [Open Watcom 1.9](https://github.com/open-watcom/open-watcom-1.9/releases),
  MD5 instalatora `6316f454f732b0705ebfe2a278dc1e59`,
  SHA-256 `binw/dos4gw.exe` `b8265123ac8a189637448618409ef3ecd2e9f3e1a47062c685a02240f688dec1`.
- SHA-256 użytych programów: XMSTEST `d4af690297deccab419baea39cad277dc59097539f959b82f9a3ad4d4f6c9394`,
  EMSRT `6600061c02bfca486436fd5623c88a01af1a52509b961109c30d14ea58ecbdbb`,
  UMBRT `9daba70010bd23896f7e0081087c1ee8b0de218a2e4a7fe3ec4792f833efa4b8`,
  DOS4GWRT `c1c6b0a188ff8c2aeedff628ccbb1ff283b505fb41db7afd34a1df972001b796`.
- MS-DOS 5 i pochodzenie licencyjne lokalnego obrazu MS-DOS pozostają
  niepotwierdzone. Próby nie obejmują całej pamięci XMS ani pomiaru wydajności.
