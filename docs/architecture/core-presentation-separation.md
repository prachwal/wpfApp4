# Projekt separacji rdzenia emulacji od prezentacji (GUI WPF)

## 1. Cel i granica problemu

Oddzielić **wykonanie emulatora** (CPU + RAM + magistrala + urządzenia + audio DSP) od **warstwy prezentacji** (okno WPF, ViewModele, nawigacja, MCP, motywy, dialogi) poprzez **opcjonalny host procesowy** `WpfApp4.Emu.Host.exe` — bez utraty wydajności w ścieżce `StepBatch` (obecny punkt odniesienia: `pc486dx2-vga` **60.67 FPS / 101.1%**).

**Nie rozdzielamy CPU od RAM/urządzeń** do osobnych procesów: przy `66 M cyc/s` odczyt RAM przez `Unsafe.ReadUnaligned` trwa ~1 ns, a IPC między procesami to µs (tysiące razy wolniej). Granicą procesu jest **cała instancja maszyny**.

## 2. Architektura docelowa

```mermaid
flowchart LR
    subgraph GUI["WpfApp4.exe (Prezentacja / Host aplikacji)"]
        UI["Moduły WPF (Views / ViewModels)"]
        MCP["McpServerHostedService (127.0.0.1:51923)"]
        Client["IMachineHostClient"]
        UI --> Client
        MCP --> Client
    end

    subgraph IPC["Transport lokalny (per instanceId)"]
        Pipe["Named Pipe (komendy, klawiatura, nośniki, telemetria, debugger)"]
        Shm["MemoryMappedFile (double-buffered framebuffer + PcmRing)"]
    end

    subgraph Core["WpfApp4.Emu.Host.exe (Rdzeń — net10.0, bez WPF)"]
        Runner["MachineHostLoop (StepFrame / StepBatch)"]
        Kbd["KeyboardMappingEngine (KeyboardProfile v1)"]
        Mach["WpfApp4.Emu.Machines.* + Cpu.* + Devices.*"]
        Runner --> Mach
        Kbd --> Mach
    end

    Client <--> Pipe <--> Runner
    UI -. zero-copy read .-> Shm
    Runner -. write frame / PCM .-> Shm
```

## 3. Co już istnieje w repo i zostaje użyte ponownie

- **Brak WPF w `src/Emulation/`** (z wyjątkiem jednego mostka `WpfApp4.Emu.Cbm.Hosting`, który wymaga przeniesienia do `src/Modules/` lub rozdzielenia części UI przed pełną kompilacją `net10.0` bez Windows).
- **Zero zależności krzyżowych** między 57 modułami `src/Modules/WpfApp4.Modules.*`.
- **Gotowe kontrakty domenowe**:
  - `IEmulatorRuntimeController` / `IEmulatorTelemetryController` (`fps`, `nominalFps`, `realTimePercent`, `totalCycles`, `clockHz`)
  - `ICpuBatchRunner.StepBatch` (**11/13 CPU**)
  - `KeyboardProfile` + `KeyboardMappingEngine` (**45/45 maszyn**, JSON v1, niezależne od WPF)
  - `PcmRing` (lock-free/batched zapis audio — udział w profilu CPU `0.05%`)
  - `McpServerHostedService` (9 narzędzi domenowych, walidacja `Origin` `403`, limit body `4 MB` `413`)

## 4. Kontrakt transportu (`WpfApp4.Emu.Host.Contracts`, `net10.0`)

### A. Kanał sterowania (`NamedPipe`, nagłówek 4 B długości + payload binarny / JSON)
- **Cykl życia**: `Ping`, `LoadMachine(machineId, profileId, config)`, `Start`, `Pause`, `Stop`, `Reset`, `Shutdown`, `SetSpeed(realtime|unlimited)`.
- **Wejście**: `KeyEvent(sourceId, hostKey, modifiers, pressed)` → `KeyboardMappingEngine`; `ReleaseSource(sourceId)`; `ReleaseAll()`; `SendText(text)`.
- **Nośniki**: `InsertMedia(slot, path, writeProtected)`, `EjectMedia(slot)` (z zachowaniem `MediaLocks` i `MediaFileVersion`).
- **Telemetria (push ~10–60×/s)**: `TelemetrySnapshot(fps, nominalFps, realTimePercent, totalCycles, clockHz, halted, faultVector)`.
- **Debugger (na żądanie)**: `DebugStep`, `DebugReadMemory(addr, len)`, `DebugSetBreakpoint`, `DebugInspect`.
- **Snapshoty**: `CaptureState(path)` / `RestoreState(path)` (poza kanałem gorącym — przez plik).

### B. Pamięć współdzielona (`MemoryMappedFile`, zero-copy)
- **Wideo (`wpfapp4-fb-<instanceId>`)**:
  - Nagłówek 64 B: `width`, `height`, `stride`, `pixelFormat`, `frameSequence` (atomowe `Volatile.Write`), `activeBuffer` (`0`/`1`).
  - Dwa bufory `BGRA32` (double buffering — GUI czyta nieaktywny bufor bez blokowania wątku emulacji).
- **Audio (`wpfapp4-pcm-<instanceId>`)**:
  - Nagłówek 64 B: `sampleRate`, `channels`, `capacityFrames`, `writeIndex`, `readIndex`, `droppedFrames`.
  - Pierścień `short[]` / `float[]` zgodny z istniejącym `PcmRing`.

## 5. Wykryte zależności do rozplątania przed pełnym wdrożeniem

1. **`WpfApp4.Emu.Cbm.Hosting`** — jedyny projekt w `src/Emulation/` z `<UseWPF>true</UseWPF>` i referencją do `WpfApp4.Abstractions`. Wyciągnąć część UI do modułu WPF, aby cały `src/Emulation/` kompilował się pod czyste `net10.0`.
2. **`FileDialogs.Show(dialog)`** — zostaje **wyłącznie po stronie GUI** (`WpfApp4.exe`). Host procesowy dostaje wyłącznie zweryfikowaną ścieżkę pliku przez `InsertMedia`.
3. **Zgody użytkownika** (`HostFolderConsent`, `NetworkConsent`, `Serial.NetworkConsent`) — pozostają wyłącznie po stronie GUI (MCP nie ma akcji ich włączającej); host dostaje aktywny stan tylko przy jawnym `true` z GUI.
4. **Watchdog i sprzątanie procesów** — `WpfApp4.exe` uruchamia `WpfApp4.Emu.Host.exe` z `parentPid`; host sam kończy pracę przy zamknięciu pipe lub śmierci procesu rodzica (brak procesów osieroconych).

## 6. Plan wdrożenia (4 fazy)

| Faza | Zakres | Kryterium odbioru |
|---|---|---|
| **Faza 0 — Kontrakty** | `WpfApp4.Emu.Host.Contracts` (`net10.0`): typy wiadomości IPC, layout nagłówków `MemoryMappedFile`, `IMachineHostClient`. | Kompilacja `net10.0` (0 WPF), testy serializacji round-trip. |
| **Faza 1 — Host procesowy (pilot)** | `WpfApp4.Emu.Host.exe` uruchamiający **jedną** maszynę (`pc486dx2-vga` lub `c64`), obraz i audio w `MemoryMappedFile`, sterowanie przez `NamedPipe`. | Boot przez MCP, obraz w oknie WPF, audio bez trzasków, `0` osieroconych procesów po zamknięciu GUI. |
| **Faza 2 — Parity & benchmark** | Porównanie `in-process` vs `out-of-process` na `pc486dx2-vga` (`FreeDOS 2043 + Jemm386`, `DIR C:\ /S >NUL`, Release). | Spadek FPS ≤ **1.5%** względem baseline **`60.67 FPS`**, `0` regresji w testach. |
| **Faza 3 — Rozszerzenie & czystość warstw** | Przełącznik trybu `InProcess` / `OutOfProcess` w `appsettings.json`, migracja kolejnych maszyn, rozdzielenie `WpfApp4.Emu.Cbm.Hosting`. | Crash test (kill hosta nie zamyka GUI), `validate-docs.ps1` i testy modułów zielone. |

## 7. Ryzyka i decyzje

- **Ryzyko**: `in-process` zostaje jako domyślny tryb do czasu spełnienia kryterium ≤ 1.5% narzutu w Fazie 2.
- **Nie wchodzi w zakres**: uruchamianie samego CPU poza procesem RAM/magistrali.
- **Związek z architekturą**: rozwinięcie [architecture.md](../architecture.md).
