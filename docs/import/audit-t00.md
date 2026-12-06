# T00: punkt odniesienia i audyt różnic

## Punkt odniesienia (2026-11-28)

- Commit bazowy: `5afd8db`. `import_verify` zielone na czystym drzewie.
- Testy: **878 zaliczonych, 0 pominiętych, 17 zestawów** (z lokalnymi ROM-ami; bez nich część testów kończy się
  wcześnie, a nadal liczy się jako zaliczona).

| Zestaw | Testy | Zestaw | Testy |
| :--- | ---: | :--- | ---: |
| Abstractions | 32 | Modules.Kaypro | 8 |
| Emu.Cpu.Mos6502 | 185 | Modules.Media | 2 |
| Emu.Machines.C64 | 232 | Modules.Msx | 20 |
| Modules.Amstrad | 15 | Modules.Music | 2 |
| Modules.Atari800 | 30 | Modules.RasterDisplay | 37 |
| Modules.Diagnostics | 1 | Modules.Settings | 15 |
| Modules.Emulator | 7 | Modules.Workspace | 4 |
| Modules.Home | 7 | Modules.ZxSpectrum | 157 |
| WpfApp4.Tests | 124 | | |

- Wzorzec regresji: `%LOCALAPPDATA%\WpfApp4\regression\T00-baseline` (poza repo), utworzony przez
  `tools/import-mcp/smoke.py` z 10 s od włączenia. Obejrzane: C64 `READY.`, CPC 6128 `Ready`,
  MSX logo C-BIOS, ZX 128 menu, Kaypro II prośba o dyskietkę (napęd pusty), Atari 800XL `READY`.

## Decyzje o współdzielonym kodzie

Metoda: diffy 13 różniących się projektów (po ujednoliceniu przestrzeni nazw, bez linii `using` i komentarzy),
przejrzane przez agenta Haiku; kandydaci sprawdzeni w kodzie tam, gdzie wskazano „potwierdzone”.
Audyt statyczny: równoważności zachowania nie testowano.

| Projekt | Decyzja | Uwagi |
| :--- | :--- | :--- |
| Emu.Abstractions | zostaje wpfApp4 | `MediaContracts.cs`: wpfApp4 ma dodatkowe `Open(fileName, data, partition)`; ścieżkowe `Open` działa tak samo (potwierdzone w diffie) |
| Emu.Cpu.Mos6502, Cpu.Z80, Devices.Ay, Devices.C64 | zostaje wpfApp4 | różnice to rozwój wpfApp4. Nie porównano testem szybkiej i pinowej ścieżki Z80 |
| Machines.C64 | zostaje wpfApp4 | `C64CycleBus.Advance` woła klawiaturę i SID poza blokadą magistrali; `MatrixKeyboard` i bufor SID mają własne blokady (potwierdzone), kaseta niezbadana |
| Machines.Atari800 | zostaje wpfApp4 | układ klawiszy `+ * < >` w wpf-app to błąd naprawiony tu (sprawdzony na prawdziwych ROM-ach). Paleta i domyślne połączenie wideo: strojenie, bez referencji sprzętowej |
| Machines.Cpc | zostaje wpfApp4 | bit „fire” joysticka różni się (0x10 tu, 0x20 w wpf-app); nie sprawdzono ze źródłem sprzętowym |
| Machines.Kaypro | zostaje wpfApp4 | Z80 PIO tryb 2 po cichu działa jak tryb 3 (potwierdzone); wpf-app też go nie implementuje, tylko rzuca wyjątek |
| Machines.Msx, Music.AdLib, Music.Sid | zostaje wpfApp4 | bez luk |
| Music.Contracts | zostaje wpfApp4, braki w T18 | komunikaty dla nieobsługiwanych rozszerzeń, odporność `Probe`, formaty SAP i ZXAY |

Poza różnicami w plikach wspólnych `import_drift` nie pokazuje funkcji, które istnieją tylko w `wpf-app`;
te zebrał osobny przegląd i trafiły do zadań T18–T23. Braki wymienione w tych zadaniach potwierdzono
przeszukaniem kodu wpfApp4. Nie przeglądano: typów kartridży Atari, skrótów klawiszowych i zdalnego API wpf-app.
