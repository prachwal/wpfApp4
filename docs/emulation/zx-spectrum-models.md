# Modele ZX Spectrum i klony

Źródła zachowania: **[F]** Fuse 1.6.0 (pliki podane w tabeli), **[T]** libspectrum 1.5.0 `timings.c`,
**[R]** oryginalny ROM uruchomiony w teście.

| ID | Zegar / T-stanów na ramkę | Najważniejsze różnice | Źródła | Sprawdzone na ROM-ie |
|---|---|---|---|---|
| `zx16` | 3,5 MHz / 69 888 | RAM tylko `$4000–$7FFF`; wyżej odczyt `$FF`, zapis ignorowany | **[F]** `spec16.c` | `P-RAMT` = 32767 |
| `zx48`, `zxplus` | 3,5 MHz / 69 888 | Spectrum+ to ta sama elektronika i ROM w nowej obudowie | — | `P-RAMT` = 65535 |
| `zxplus2a` | 3,5469 MHz / 70 908 | ROM-y i port `$1FFD` jak w +3, bez uPD765 | **[F]** `specplus2a.c` | menu: `Drive M: available` |
| `pentagon128` | 3,584 MHz / 71 680 | stronicowanie 128K, wbudowany Beta 128 | **[F]** `pentagon.c`, `beta.c`, `z80_ops.c`; **[T]** | menu 128 → TR-DOS 5.03, `LIST`, `LOAD` |
| `tc2048` | 3,5 MHz / 69 888 | SCLD, wbudowany Kempston, pełne dekodowanie portów | **[F]** `tc2048.c`, `scld.c` | start i pełny RAM |
| `ts2068` | 3,528 MHz / 58 688 (60 Hz) | SCLD, EXROM 8 KB, port `$F4`, AY na `$F5`/`$F6`, 2 joysticki | **[F]** `ts2068.c`, `tc2068.c`, `joystick.c`; **[T]** | start i pełny RAM |

## Uproszczenia i braki

- **Pentagon, reset:** maszyna startuje w menu 128. Fuse po resecie włącza ROM Beta; z użytym TR-DOS 5.03 w tym
  emulatorze kończyło się to pustym ekranem w 48 BASIC.
- **Beta 128:** obrazy `.trd` tylko do odczytu, UI i MCP obsługują napęd A, brak `.scl`. Beta jest tylko w Pentagonie.
- **Timex hi-res:** ramka ma 256 pikseli, więc każda para pikseli hi-res jest uśredniana. Pełne 512 px wymaga rozmiaru
  ramki zależnego od modelu.
- **Timex:** brak kartridży DOCK (`.dck`) i snapshotów `.z80` Timexa (są odrzucane). Snapshot Spectrum wczytany na
  TS2068 przełącza na model Sinclair.
- Żaden model nie emuluje contention pamięci, floating bus ani efektów w środku ramki.

## ROM-y (`roms/zxspectrum/`, poza repozytorium)

| Plik | SHA1 | Skąd | Prawa |
|---|---|---|---|
| `zx-spectrum-pentagon.rom` (ROM 0 + ROM 1) | `a584272f21dc82c14b7d4f1ed440e23a976e71f0` | github `Abdess/retrobios`; połówki zgodne z Sinclair Wiki | ROM 1: Amstrad; ROM 0: brak jasnej zgody |
| `trdos.rom` (TR-DOS 5.03, „alternative dump”) | `21695e3f2a8f796386ce66eea8a246b0ac44810c` | jw.; Sinclair Wiki i MAME `trd503.rom` | Technology Research Ltd 1986; brak jasnej zgody |
| `zx-spectrum-tc2048.rom` | `febb2d495b6eda7cdcb4074935d6e9d9f328972d` | oficjalne wydanie Fuse 1.6.0 | Amstrad zezwala na dystrybucję |
| `zx-spectrum-ts2068.rom` | z plików `tc2068-0.rom` (`1446cb27…`) i `tc2068-1.rom` (`7e265a2c…`) | oficjalne wydanie Fuse 1.6.0 | jw. |

`zx16` i `zxplus` używają `zx-spectrum.rom`, a `zxplus2a` używa `zx-spectrum-plus3.rom`.
