# FRACTAL.EXE

Benchmark DOS w trybie tekstowym 80×25. Próbkuje zbiór Mandelbrota, zbiór Julii albo Burning Ship na siatce 58×19, z limitem 32 iteracji na punkt. Po obliczeniach pokazuje fraktal i czas w milisekundach. Pomiar używa zegara PIT (około 1000 tików/s) i obejmuje obliczenia siatki. Rysowanie odbywa się po pomiarze.

- **Góra/Dół** wybiera fraktal.
- **Lewo/Prawo** wybiera arytmetykę programową lub sprzętową x87. Wersja programowa działa również przy zainstalowanym koprocesorze.
- **Enter** mierzy wybrany wariant. **F2** mierzy oba dostępne warianty dla tego samego fraktala.
- **Esc** kończy program.

Program używa informacji o koprocesorze z BIOS-u (INT 11h). Gdy BIOS nie zgłasza x87, dostępna jest arytmetyka programowa. Wariant programowy korzysta z liczb stałoprzecinkowych z 12 bitami części ułamkowej, a x87 z typu `double`. Czasy porównują te dwie metody na tej samej siatce i przy tym samym limicie iteracji. Zaokrąglenia mogą zmieniać pola na granicach fraktala.

## Budowanie i uruchamianie

W WSL z Open Watcom 2:

```bash
bash tools/fractal/build.sh
```

`make dos-exes` umieszcza program również w `media/dos/shared/BENCH`. Skrypt `tools/update-image-executables.py` kopiuje go do `C:\BENCH` na obrazach z tym katalogiem. W DOS-ie uruchom `C:\BENCH\FRACTAL`.
