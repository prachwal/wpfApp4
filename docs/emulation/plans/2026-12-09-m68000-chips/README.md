# Układy maszyn 68000: plan dla Codex i Luna

> **Dla wykonawcy:** czytaj ten plik i **jeden** plik maszyny. Wykonuj jedno zadanie naraz. Pola `- [ ]` służą do śledzenia.

**Cel:** doimplementować brakujące układy w istniejących maszynach z 68000: Amiga 500, Sinclair QL, Atari ST,
Macintosh, Apple Lisa, Sharp X68000 (oraz drobne rzeczy w Mega Drive i konsoli 68000).

**Architektura:** bez nowej infrastruktury. Układ trafia do projektu maszyny w `src/Emulation`, a układ potrzebny
dwóm maszynom do `src/Emulation/WpfApp4.Emu.Abstractions/Chips` (przestrzeń `WpfApp4.Emu.Abstractions.Chips`).
Moduł w `src/Modules` tylko łączy układ z oknem, mediami, dźwiękiem i MCP.

**Stos:** .NET 10, C# 14, xUnit, WPF.

**Źródło wymagań:** `AGENTS.md` (nadrzędne), [lista braków](../../machine-capabilities-checklist.json),
[wcześniejsze plany maszyn](../m68000/README.md).

## Stan

plan. Aktualizacja: 2026-12-09.

## Role

| Rola | Model | Robi |
|---|---|---|
| **Codex (koordynator i recenzent)** | mocniejszy niż Luna (`/model`) | wybiera zadanie, zleca je Lunie, sprawdza różnice i testy, uruchamia aplikację, commituje |
| **Luna (wykonawca)** | `gpt-6-luna` | pisze test, kod i dokumentację **jednego** zadania; nie commituje i nie wychodzi poza listę plików |

Użytkownik decyduje o kierunku, scalaniu gałęzi i wysyłaniu na serwer.

## Zanim zaczniesz (koordynator)

1. W tym samym katalogu pracują inne narzędzia (2026-12-09: Antigravity przy scalaniu układów, Claude).
   **Nie pracuj we wspólnym katalogu.** Dla każdej maszyny zrób osobny worktree z gałęzią `chips/<maszyna>` od `main`,
   dopiero gdy scalanie układów i ten plan są zacommitowane.
2. Skopiuj do worktree lokalny katalog `roms/` (jest ignorowany przez git i **nigdy** nie trafia do repozytorium).
3. Sprawdź `pwsh -File scripts/emulation-checklist.ps1 report -Machine <id>` i bieżący kod: plan opisuje stan
   z 2026-12-09, inne prace mogły przenieść klasy.
4. Zadanie Claude, **nie bierz go:** bezpieczeństwo plików dyskietek w Atari ST.

## Reguły dla każdego zadania

1. Najpierw test, uruchomienie (ma **nie przejść**), potem minimalny kod, ten sam test (ma przejść).
2. Nie zgaduj sprzętu. Przy znaczniku **[ZE ŹRÓDŁA]** pierwszym krokiem jest przepisanie tabeli rejestrów i protokołu
   z podanego źródła do dokumentu maszyny; koordynator zatwierdza ją **przed** kodem. Gdy źródło mówi inaczej niż
   plan, wygrywa źródło, a różnicę zapisujesz w raporcie.
3. Zachowanie jak w sprzęcie (bity, aktywny poziom, dekodowanie adresów). Każda taka osobliwość ma test.
4. Ścieżki gorące: zero alokacji, pomiar przed i po (Release, najlepszy z kilku), znacznik
   `// perf-reviewed RRRR-MM-DD: ...`, liczby w opisie commita. Funkcja wyłączona nie kosztuje nic mierzalnego.
5. Nowy stan w migawce to parametr opcjonalny z wartością domyślną, żeby stare zapisy się wczytywały.
6. Plik z hosta: `IMediaHolder`, `MediaLocks.Claim` pod `MediaLocks.Sync`, `MediaFileVersion`; plik zmieniony na
   zewnątrz dostaje kopię `.conflict-*`. Wzór: `AmigaEmulatorSession`.
7. Okna plików tylko przez `FileDialogs.Show`. Napisy tylko w `Strings.resx` i `Strings.pl.resx`.
8. Nowa funkcja użytkownika jest dostępna i widoczna przez MCP (kontrakt w `EmulatorExtensionContracts.cs`).
   Zgody sieciowe i portów hosta zostają u użytkownika, MCP ich nie ustawia.
9. W tej samej zmianie: checklista (tylko skryptem `emulation-checklist.ps1`), `machines-roadmap.md`, dokument
   maszyny, `docs/mcp-coverage.md` gdy zmienia się MCP.
10. 0 ostrzeżeń, 0 błędów. Testy bez ROM-u pomijają się z czytelnym powodem.

## Czego recenzent szuka najpierw

1. Zapis stanu sprzed zmiany nie wczytuje się albo wczytuje się z niespójnymi rejestrami.
2. Plik dyskietki zostaje nadpisany po wczytaniu stanu lub po zmianie na zewnątrz.
3. Układ bez nic do roboty spowalnia klatkę.
4. Brak ROM-u lub zły rozmiar pliku wywraca moduł zamiast dać komunikat.
5. Przerwanie nie gaśnie po obsłużeniu (maszyna wisi w procedurze przerwania) albo gaśnie samo przy potwierdzeniu.

## Weryfikacja i commit

```powershell
dotnet build WpfApp4.slnx --nologo -v minimal
dotnet test tests/Emulation/WpfApp4.Emu.Machines.<Nazwa>.Tests --no-build --nologo -v minimal
dotnet test tests/Modules/WpfApp4.Modules.<Nazwa>.Tests --no-build --nologo -v minimal
dotnet test tests/WpfApp4.Tests --no-build --nologo -v minimal
pwsh -NoProfile -File scripts/emulation-checklist.ps1 validate
pwsh -NoProfile -File scripts/validate-docs.ps1
```

Po testach koordynator uruchamia aplikację i sprawdza zadanie przez MCP `wpfapp4-runtime` (`machines_control`,
`emulator_control`, `emulator_media`, zrzut ekranu) zgodnie z polem **Odbiór**. Zielone testy to za mało: błąd
w obrazie Amigi (2026-12-08) przeszedł wszystkie testy i wyszedł dopiero po uruchomieniu Workbencha.

Commit po każdym zadaniu na gałęzi `chips/<maszyna>`, z wymienionymi plikami. Bez `push` i bez scalania.

## Raport Luny (po każdym zadaniu)

Cztery punkty: co działa, wynik testów (liczby), czego **nie** sprawdzono, gdzie plan nie zgadzał się z kodem lub
źródłem. Po trzech nieudanych poprawkach koordynator przerywa i pyta użytkownika.

## Kolejność

Najpierw maszyny, które da się uruchomić z prawdziwym ROM-em.

| # | Plik | Firmware lokalnie | Uwagi |
|---|---|---|---|
| 1 | [00-wspolne.md](00-wspolne.md) S1, S2 | nie dotyczy | debugger 24-bit i dźwięk stereo; potrzebne dalej |
| 2 | [01-amiga.md](01-amiga.md) | **jest** (`kick13.rom`) | |
| 3 | [02-sinclair-ql.md](02-sinclair-ql.md) | **jest** (`ql_js.rom`) | |
| 4 | [03-atari-st.md](03-atari-st.md) | **jest** (EmuTOS) | |
| 5 | [00-wspolne.md](00-wspolne.md) S3, S4 | nie dotyczy | SCC i MFP dla Maca i X68000 |
| 6 | [04-macintosh.md](04-macintosh.md) | **brak** | bez ROM-u tylko testy jednostkowe |
| 7 | [05-x68000.md](05-x68000.md) | **brak** | jak wyżej |
| 8 | [06-apple-lisa.md](06-apple-lisa.md) | **brak** | najwięcej protokołów do ustalenia ze źródeł |
| 9 | [07-megadrive-i-konsola.md](07-megadrive-i-konsola.md) | nie dotyczy | opcjonalne |

Brak firmware dla Maca, Lisy i X68000: nie znaleziono po nazwach plików w `E:\emulators` ani w
`kod\personal-004` (2026-12-09). Przed krokiem 6 poproś użytkownika o pliki; nie pobieraj ich sam.

## Polecenie startowe dla koordynatora

```text
Przeczytaj AGENTS.md i docs/emulation/plans/2026-12-09-m68000-chips/README.md. Jesteś koordynatorem i recenzentem.
Weź pierwsze niezrobione zadanie według tabeli "Kolejność". Zleć je Lunie (gpt-6-luna) z tym README, plikiem maszyny
i numerem zadania. Po jej raporcie sam uruchom komendy z "Weryfikacja i commit", przejrzyj różnice według "Czego
recenzent szuka najpierw", sprawdź "Odbiór" w aplikacji, zacommituj na gałęzi chips/<maszyna> i przejdź dalej.
```
