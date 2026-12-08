# Plan wykonawczy: maszyny z procesorem Motorola 68000

## Cel i zakres

Zestaw niezależnych, samowystarczalnych planów wdrożenia komputerów (oraz jednej konsoli) z procesorem **Motorola 68000**, zaprojektowanych z myślą o **małym, prostym modelu wykonawczym** (klasy „Luna” / szybki model roboczy). Każdy plik zawiera gotowe nazwy projektów, klas, mapy pamięci, małe atomowe kroki z konkretnym testem po każdym etapie oraz jawną listę rzeczy, których **nie wolno** robić przedwcześnie (granice MVP).

**Warunek wstępny dla wszystkich maszyn:** zrealizowany rdzeń `WpfApp4.Emu.Cpu.M68000` według [planu procesora Motorola 68000](../2026-12-07-cpu-m68000-plan.md).

## Stan

- **Status:** `implemented`
- **Aktualizacja:** `2026-12-08`
- Wszystkie osiem maszyn ma osobny commit i weryfikację. Zakres sprzętu poszczególnych MVP opisują ich plany; kilka maszyn pozostaje jawnie częściowych.

---

## Kolejność realizacji (od najprostszej do najbardziej złożonej)

| # | Plik | Maszyna | Id modułu | Złożoność | Główne zadanie techniczne |
|---:|---|---|---|---|---|
| 1 | [01-console68000.md](01-console68000.md) | Konsola 68000 (SBC) | `console68000` | Minimalna | Rozruch `Cpu68000`, RAM/ROM, terminal tekstowy, ładowanie `.bin` |
| 2 | [02-sinclair-ql.md](02-sinclair-ql.md) | Sinclair QL | `sinclairql` | Niska–średnia | 68008 (szyna 8-bit), framebuffer ZX8301, IPC 8049, Microdrive `.mdv` |
| 3 | [03-macintosh-classic.md](03-macintosh-classic.md) | Apple Macintosh 128K/512K/Plus | `macintosh` | Niska–średnia | 1-bit framebuffer 512×342, VIA 6522, SCC 8530, audio PWM, IWM |
| 4 | [04-atari-st.md](04-atari-st.md) | Atari ST (520ST/1040ST) | `atarist` | Średnia | Shifter (3 tryby), MFP 68901, ACIA 6850/IKBD, YM2149, WD1772 |
| 5 | [05-sega-megadrive.md](05-sega-megadrive.md) | Sega Mega Drive / Genesis | `megadrive` | Średnia–wysoka | 68000 + Z80, VDP (kafelki/sprajty/DMA), YM2612 + SN76489 |
| 6 | [06-apple-lisa.md](06-apple-lisa.md) | Apple Lisa | `applelisa` | Wysoka | MMU segmentowe + `BERR`, 2× VIA 6522, framebuffer 720×364, dyski |
| 7 | [07-amiga-500.md](07-amiga-500.md) | Commodore Amiga 500 (OCS partial PAL) | `amiga` | Bardzo wysoka | OVL/bus, CIA8520, INTENA/INTREQ/DMACON and basic LoRes Denise; Copper/Blitter/Paula deferred |
| 8 | [08-sharp-x68000.md](08-sharp-x68000.md) | Sharp X68000 | `x68000` | Bardzo wysoka | Częściowy CZ-600C: IPL overlay, 1 MiB RAM, SRAM i bitmapowe TVRAM; pozostałe układy etapami |

---

## Zasady obowiązkowe dla prostego modelu wykonawczego

Wykonuj **dokładnie jeden etap naraz**, bez „ulepszania przy okazji” i bez zgadywania nieopisanych funkcji:

1. **Rozdział warstw (nieprzekraczalna granica):**
   - `src/Emulation/WpfApp4.Emu.Machines.<Nazwa>` — wyłącznie C# bez WPF, referencje tylko do `Emu.Abstractions`, `Emu.Runtime`, `Emu.Cpu.M68000` (i ewentualnych `Emu.Devices.*` / `Emu.Media.*`).
   - `src/Modules/WpfApp4.Modules.<Nazwa>` — cienki moduł UI (`IAppModule`, `*EmulatorSession`, `*ViewModel`, `*Templates.xaml`), zero logiki sprzętu w XAML/code-behind (`.xaml.cs` ma tylko `InitializeComponent()`).
2. **DI i wielokrotne kopie (`MachineInstances`):**
   - W `*Module.RegisterServices` rejestruj sesję, ViewModel i `IEmulatorRuntimeController` jako **`AddScoped`** (nigdy `AddSingleton`!).
   - Wpisz moduł do `src/WpfApp4/appsettings.json` (`App:Modules:Entries`) i dodaj projekty do `WpfApp4.slnx`.
3. **Wydajność w gorącej pętli (`0 B` alokacji):**
   - W metodach `Read`/`Write`/`Advance`/renderowaniu linii: zero LINQ, zero `new` na cykl, zero logowania i zdarzeń per cykl.
   - Używaj `IM68kBus` i (gdy RAM jest płaski) `IDirectBigEndianRamBus` z `WpfApp4.Emu.Abstractions`.
   - Dla każdej maszyny dodaj test wydajności w `Release` (best of 5, `0 B` alokacji) i komentarz `// perf-reviewed YYYY-MM-DD: ...`.
4. **Nośniki, pliki i ROM-y:**
   - **Nigdy nie wrzucaj plików ROM do repozytorium.** Testy wymagające ROM-u z `roms/<id>/` pomijają się, gdy pliku brak.
   - Każdy napęd z plikiem hosta implementuje `IMediaHolder` i rejestruje się przez `MediaLocks.Claim` / `MediaLocks.Sync` oraz zapisuje przez `MediaFileVersion`.
   - Okna wyboru plików otwieraj wyłącznie przez `FileDialogs.Show` (nigdy `ShowDialog`).
5. **UI, lokalizacja i motyw:**
   - Wszelkie napisy UI trafiają do `Resources/Strings.resx` (`en-US`) i `Resources/Strings.pl.resx` (`pl-PL`) — zero tekstów na sztywno w XAML/VM.
   - Kolory i pędzle tylko przez `{DynamicResource ...}`.
   - W ViewModelu używaj `partial` properties z `[ObservableProperty]` i `[RelayCommand]`, a do logów `[LoggerMessage]`.
6. **Checklista emulacji i dokumentacja (w tej samej zmianie):**
   - Utwórz wpis: `pwsh -File scripts/emulation-checklist.ps1 new -Machine <id> -Name "<Nazwa>" -Module WpfApp4.Modules.<Nazwa> -Models <profile> -Formats <rozszerzenia>`.
   - Ustawiaj statusy wyłącznie przez `scripts/emulation-checklist.ps1 set` i kończ przez `validate`.
   - Zaktualizuj tabelę w [machines-roadmap.md](../../machines-roadmap.md), `docs/architecture.md` i uruchom `pwsh -NoProfile -File scripts/validate-docs.ps1`.

---

## Pliki ROM i binaria testowe (zawsze ignorowane w git)

Wszystkie pliki ROM, obrazy dysków i pliki `.bin` służą **wyłącznie do lokalnej weryfikacji implementacji sprzętowej**. Repozytorium ma już gotowe reguły w `.gitignore`:

- `**/roms/*` (z wyjątkiem `!/roms/manifest.json`) — każdy podkatalog `roms/<maszyna>/` jest automatycznie ignorowany przez git.
- `tests/Emulation/WpfApp4.Emu.Cpu.M68000.Tests/Vectors/SingleStepTests-m68000/` — pobrane wektory CPU są ignorowane.

**Zasada testów:** żaden test nie może wymagać obecności plików w `roms/` do przejścia CI — gdy pliku brak, test pomija się z czytelnym powodem.

| Maszyna | Katalog lokalny (git-ignored) | Rekomendowane legalne / otwarte pliki do weryfikacji |
|---|---|---|
| Konsola 68000 | `roms/console68000/` | Wbudowany firmware + własne `.bin` z `vasm` / `EASy68K` |
| Sinclair QL | `roms/sinclairql/` | **Minerva ROM** (open-source zamiennik QDOS) lub lokalny zrzut `ql_js.rom` |
| Macintosh 128K/Plus | `roms/macintosh/` | Lokalny zrzut `mac-128k.rom` / `mac-plus.rom` z własnego sprzętu + obrazy diagnostyczne |
| Atari ST | `roms/atarist/` | **EmuTOS** (`etos192k.img`, GPL) lub lokalny zrzut `tos104.img` |
| Sega Mega Drive | `roms/megadrive/` | **240p Test Suite (MD)**, otwarte ROM-y testowe VDP/YM2612, własne `.bin` ze **SGDK** |
| Apple Lisa | `roms/applelisa/` | Lokalny zrzut `boot_h.rom` + bezpłatnie udostępniony przez CHM **Lisa OS** |
| Amiga 500 | `roms/amiga/` | **AROS 68k ROM** (open-source), **DiagROM** (diagnostyka sprzętu), legalny `kick13.rom` (Amiga Forever) |
| Sharp X68000 | `roms/x68000/` | Opcjonalne lokalne `iplrom.dat` (128 KiB) i `cgrom.dat` (768 KiB); status prawny i dostępność niepotwierdzone |

---

## Wspólna definicja ukończenia (DoD) dla każdej maszyny

- [ ] Projekty `Emu.Machines.<Nazwa>`, `Modules.<Nazwa>` i odpowiadające testy dodane do `WpfApp4.slnx`.
- [ ] `dotnet build WpfApp4.slnx --nologo -v minimal` → `0` błędów, `0` ostrzeżeń.
- [ ] Testy jednostkowe magistrali, układów, pamięci, nośników i migawek przechodzą (`dotnet test ...`).
- [ ] Benchmark w `Release` potwierdza `0 B` alokacji na krok i ma komentarz `// perf-reviewed`.
- [ ] W uruchomionej aplikacji przez MCP: `machines_control` (`add`, `open`), `emulator_control` (`power_on`, `run`, `status`, `debug_*`, `reset`, `power_off`), `machines_control` (`remove`).
- [ ] Zaktualizowane: `machine-capabilities-checklist.json` (`validate` = OK), `machines-roadmap.md`, `architecture.md`, `validate-docs.ps1` = OK.

## MCP

Wszystkie maszyny z tej serii są sterowane przez wspólne narzędzia MCP (`machines_control`, `emulator_control`, `emulator_media`, `renderer_capture`) poprzez kontrakty `IEmulatorRuntimeController`, `IEmulatorProfileSelector`, `IEmulatorStateController`, `IEmulatorDebuggerController`, `IEmulatorCaptureController` i `IEmulatorDisplayOptions`.

## Powiązane materiały

- [Plan procesora Motorola 68000](../2026-12-07-cpu-m68000-plan.md)
- [Architektura WpfApp4](../../../architecture.md)
- [Inwentarz maszyn i kontrakty](../../machines-roadmap.md)
- [Standard dokumentacji](../../../documentation-standard.md)
