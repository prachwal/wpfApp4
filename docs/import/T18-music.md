# T18 · Odtwarzacz muzyki: co zostało do rozstrzygnięcia

## T18.04 · Format SAP (wstrzymane)

Wymaga decyzji projektowej, więc nie zrobiono go w tej partii.

- **Co trzeba rozstrzygnąć:** czy POKEY (układ Atari) wydzielić do osobnego projektu `WpfApp4.Emu.Devices.Pokey` (jak `Devices.Ay`), czy trzymać go przy formacie SAP. Obecnie wpfApp4 nie ma POKEY poza maszyną `Machines.Atari800`.
- **Procesor:** SAP wykonuje kod 6502. Gotowy jest `WpfApp4.Emu.Cpu.Mos6502`, więc nie trzeba go kopiować (tak jak ZXAY używa Z80 z wpfApp4).
- **Źródło do przeniesienia:** `wpf-app/src/Emulation/Music/WpfApp.Emu.Music/Sap/SapFormat.cs` (ok. 390 linii).
