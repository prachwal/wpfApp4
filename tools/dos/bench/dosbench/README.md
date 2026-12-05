# dosbench - mikrobenchmark CPU i FPU dla emulowanego IBM PC

`BENCH.COM` mierzy koszt pojedynczych instrukcji 8088 i 8087 w **taktach zegara CPU** (4,77 MHz) z dokładnością 0,1 taktu.
Czas pochodzi z licznika tików BIOS (0040:006C, 18,2 Hz; jeden tik = 262144 taktów CPU). Każdy test synchronizuje się na krawędź
tiku i działa 36 tików (~2 s); wynik = czas iteracji pętli / liczba powtórzeń ciała, minus narzut pętli (test „pętla pusta”).
Rozdzielczość to ±1 tik na 36 (około ±3%), a w wynikach jest też czas obsługi przerwania zegara BIOS.
Program używa wyłącznie instrukcji 8086/8087 (asembler jest wywoływany z `.arch i8086`, więc odrzuci każdą instrukcję 186+), dlatego
działa też na prawdziwym sprzęcie.

## Budowa i uruchomienie

```bash
# w WSL (GNU binutils; nie potrzeba NASM-a ani kompilatora 16-bitowego)
bash tools/dosbench/build.sh                    # -> tools/dosbench/BENCH.COM (~4,4 KB)

# obraz dysku z BENCH.COM w katalogu głównym
python tools/make-freedos-hdd.py --floppy <FreeDOS 1.3 x86BOOT.img> --out images/ibm-pc-5150/freedos-hdd-10mb.img --add tools/dosbench/BENCH.COM
```

Potem w aplikacji (IBM PC z dyskiem C:) wpisz `BENCH`. Albo bez GUI, w emulatorze z testu:

```powershell
$env:DOSBENCH_OUT = "$PWD\bench-out.txt"
dotnet test test/WpfApp.Emu.Tests -c Release --filter DosBenchmarkRun
```

(Test jest pomijany bez `DOSBENCH_OUT`; zapisuje cały wydruk programu, w którym linie bywają zdublowane, bo ekran jest próbkowany w trakcie rysowania.)

## Wyniki emulatora (model 8088 + czas 8087) a dokumentacja Intela

„8088” = magistrala 8-bitowa: każdy dostęp do słowa w pamięci kosztuje 4 takty więcej niż w 8086.
Podane wartości 8088 to liczby z dokumentacji (zakresy dla instrukcji zależnych od danych), a 8087 to wartości typowe z karty katalogowej.

| test | emulator | dokumentacja | uwagi |
|---|---|---|---|
| nop | 3,0 | 3 | |
| mov ax,bx | 2,0 | 2 | |
| add ax,bx | 3,0 | 3 | |
| inc ax | 2,0 | 2 | poprawione (było 3) |
| xchg ax,bx | 3,0 | 3 | |
| mov ax,[bx] | 16,9 | 17 | 8088 (słowo: +4) |
| mov [bx],ax | 17,9 | 18 | 8088 |
| mov al,[bx] | 12,7 | 13 | bajt: bez dopłaty |
| push ax + pop ax | 26,9 | 27 | 8088 (15 + 12) |
| shl ax,1 | 2,0 | 2 | |
| cmp + jne (skok wykonany) | 18,9 | 19 | |
| mul cx | 117,3 | 118–133 | w granicy rozdzielczości pomiaru |
| imul cx | 126,9 | 128–154 | j.w. |
| mov+xor+div bx | 150,9 | 144–162 + 7 | |
| rep movsw, 256 słów | 6464 | 6423 | 8088: 9 + 25n; +~40 to przerwania zegara |
| rep stosb, 256 bajtów | 2604 | 2579 | |
| int 60h + iret | 116,4 | 71 + 44 = 115 | 8088 |
| fadd + fsub (+ FWAIT) | 171,9 | ~170 + | 8087 jest teraz modelowany |
| fmul + fdiv | 300,2 | ~295 + | |
| fsqrt + fmul | 282,7 | ~280 + | |
| fxch | 12,5 | 10–15 | |
| fld + fstp m64 | 179,0 | ~150 + EA | |
| fild + fistp m16 | 171,9 | ~140 + EA | |

Co zmieniły poprawki (commity z taktowaniem): `inc/dec reg16` 2 takty, `ret` 16, `retf` 26, `iret` 32; model 8088
(`Cpu8086(is8088)`: +4 takty na każde słowo przez 8-bitową magistralę, domyślnie w IBM PC, `Emulation:PcCpu8088=false` wymusza 8086; bez opcji model wynika z parametru `cpu` płyty);
czas 8087 (`Fpu8087Timing`): koprocesor liczy równolegle, procesor płaci typowy czas instrukcji przy `WAIT` albo następnym `ESC`.

Czego model nadal nie robi: kolejki pobierania instrukcji 8088 (na prawdziwym sprzęcie pętla `nop` jest ograniczona szybkością
pobierania, ok. 4 takty na bajt), czasu zależnego od danych (`mul`/`div`/`fprem`… liczą wartość typową/minimalną), pełnej precyzji 80-bitowej.
