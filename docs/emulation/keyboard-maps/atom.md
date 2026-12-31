# Acorn Atom — mapa klawiszy (referencyjna dla #3)

Źródło prawdy: [atom.physical-default.json](../../../src/Emulation/WpfApp4.Emu.Machines.Atom/Keyboard/atom.physical-default.json), wyprowadzone z [AtomBus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Atom/AtomBus.cs).

- Matryca: **10 kolumn × 6 wierszy**, stan aktywny niski (`active-low`).
- Sygnały dedykowane (poza matrycą): `CTRL` (`PPI_PB6`), `SHIFT` (`PPI_PB7`).

| Host (`PcKey`) | Modyfikatory | Guest ID | Sprzęt (`col,row` / sygnał) | Alias | Uwagi |
|---|---|---|---|---|---|
| `Space` | — | `SPACE` | `(9, 0)` | | |
| `OemOpenBrackets` | — | `LBRACKET` | `(8, 0)` | | `[` |
| `OemPipe` | — | `BACKSLASH` | `(7, 0)` | | `\` |
| `OemCloseBrackets` | — | `RBRACKET` | `(6, 0)` | | `]` |
| `Escape` | — | `ESCAPE` | `(5, 0)` | | |
| `Left` / `Right` | — | `LEFT_RIGHT` | `(3, 0)` | tak | Współdzielony klawisz; kierunek przez `SHIFT` |
| `Up` / `Down` | — | `UP_DOWN` | `(2, 0)` | tak | Współdzielony klawisz; kierunek przez `SHIFT` |
| `Enter` | — | `RETURN` | `(6, 1)` | | |
| `Backspace` / `Delete` | — | `DELETE` | `(4, 1)` | tak | |
| `D0`–`D3` | — | `0`–`3` | `(3,1)..(0,1)` | | |
| `D4`–`D9` | — | `4`–`9` | `(9,2)..(4,2)` | | |
| `D8` | `Shift` | `COLON` | `(3, 2)` | | US `Shift+8` → Atom `*` |
| `OemSemicolon` | — | `SEMICOLON` | `(2, 2)` | | `;` |
| `OemComma` | — | `COMMA` | `(1, 2)` | | `,` |
| `OemMinus` | — | `MINUS` | `(0, 2)` | | `-` |
| `OemQuestion` | — | `SLASH` | `(8, 3)` | | `/` |
| `OemPeriod` | — | `PERIOD` | `(7, 3)` | | `.` |
| `A`–`G` | — | `A`–`G` | `(6,3)..(0,3)` | | |
| `H`–`Q` | — | `H`–`Q` | `(9,4)..(0,4)` | | |
| `R`–`Z` | — | `R`–`Z` | `(9,5)..(1,5)` | | |
| `LeftCtrl` / `RightCtrl` | — | `CTRL` | `signal: PPI_PB6` | tak | |
| `LeftShift` / `RightShift` | — | `SHIFT` | `signal: PPI_PB7` | tak | |
