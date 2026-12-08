# Układy maszyn 68000: plan prac

> **Dla wykonawcy:** przeczytaj ten plik i dokument zadania. Wykonuj jedno zadanie naraz. Pola `- [ ]` służą do śledzenia.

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

## Współpraca

Użytkownik ustala kierunek i zatwierdza decyzje produktowe. Zadanie można wykonać samodzielnie albo delegować, jeśli
dostępne narzędzia i zakres na to pozwalają. Delegowanie nie zmienia zakresu ani zasad repozytorium. Nie commituj,
nie wypychaj zmian i nie scalaj gałęzi bez wyraźnej prośby użytkownika.

## Zanim zaczniesz

1. Sprawdź `git status` i ustal właściwe miejsce pracy, jeśli są równoległe zmiany. Nie zakładaj, że `main` jest
   aktualną bazą ani że wolno tworzyć worktree lub gałąź bez uzgodnienia.
2. Sprawdź `pwsh -NoProfile -File scripts/emulation-checklist.ps1 report -Machine <id>` i bieżący kod. Plan opisuje
   stan z 2026-12-09; prace równoległe mogły przenieść lub zmienić klasy.
3. ROM-y są lokalnymi, opcjonalnymi plikami ignorowanymi przez Git. Nie kopiuj ich automatycznie ani nie pobieraj.
   Bez ROM-u wykonaj testy możliwe do uruchomienia i opisz odbiór systemowy jako niezweryfikowany.
4. Bezpieczeństwo plików dyskietek Atari ST jest równoległym zadaniem innej osoby. Nie modyfikuj tych samych plików;
   sprawdź stan bieżący przed rozpoczęciem.

## Reguły dla każdego zadania

1. Dla zmiany kodu najpierw dodaj test regresyjny, uruchom go (ma **nie przejść**), następnie wprowadź minimalną
   poprawkę i uruchom ten sam test. Dla prac dokumentacyjnych opisz kryterium weryfikacji zamiast tworzyć sztuczny test.
2. Nie zgaduj sprzętu. Przy znaczniku **[ZE ŹRÓDŁA]** pierwszym krokiem jest przepisanie tabeli rejestrów i protokołu
   z podanego źródła do dokumentu maszyny; koordynator zatwierdza ją **przed** kodem. Gdy źródło mówi inaczej niż
   plan, wygrywa źródło, a różnicę zapisujesz w raporcie.
3. Zachowanie jak w sprzęcie (bity, aktywny poziom, dekodowanie adresów). Każda taka osobliwość ma test.
4. Gdy zmiana dotyka gorącej ścieżki albo dodaje funkcję stale sprawdzaną w pętli emulacji, stosuj reguły wydajności
   z `AGENTS.md`: pomiar przed i po tą samą metodą w Release oraz komentarz `perf-reviewed`. Nie wymagaj pomiaru dla
   kodu, który nie wpływa na wydajność.
5. Nowy stan w migawce to parametr opcjonalny z wartością domyślną, żeby stare zapisy się wczytywały.
6. Plik z hosta: `IMediaHolder`, `MediaLocks.Claim` pod `MediaLocks.Sync`, `MediaFileVersion`; plik zmieniony na
   zewnątrz dostaje kopię `.conflict-*`. Wzór: `AmigaEmulatorSession`.
7. Okna plików tylko przez `FileDialogs.Show`. Napisy tylko w `Strings.resx` i `Strings.pl.resx`.
8. Nowa funkcja użytkownika jest dostępna i widoczna przez MCP (kontrakt w `EmulatorExtensionContracts.cs`).
   Zgody sieciowe i portów hosta zostają u użytkownika, MCP ich nie ustawia.
9. W tej samej zmianie: checklista (tylko skryptem `emulation-checklist.ps1`), `machines-roadmap.md`, dokument
   maszyny, `docs/mcp-coverage.md` gdy zmienia się MCP.
10. Build ma 0 ostrzeżeń i 0 błędów. Testy zależne od ROM-u są pomijane z czytelnym powodem; pozostałe testy muszą
    działać bez firmware.

## Czego recenzent szuka najpierw

1. Zapis stanu sprzed zmiany nie wczytuje się albo wczytuje się z niespójnymi rejestrami.
2. Plik dyskietki zostaje nadpisany po wczytaniu stanu lub po zmianie na zewnątrz.
3. Układ bez nic do roboty spowalnia klatkę.
4. Brak ROM-u lub zły rozmiar pliku wywraca moduł zamiast dać komunikat.
5. Przerwanie nie gaśnie po obsłużeniu (maszyna wisi w procedurze przerwania) albo gaśnie samo przy potwierdzeniu.

## Weryfikacja

```powershell
dotnet build WpfApp4.slnx --nologo -v minimal
dotnet test tests/Emulation/WpfApp4.Emu.Machines.<Nazwa>.Tests --no-build --nologo -v minimal
dotnet test tests/Modules/WpfApp4.Modules.<Nazwa>.Tests --no-build --nologo -v minimal
dotnet test tests/WpfApp4.Tests --no-build --nologo -v minimal
pwsh -NoProfile -File scripts/emulation-checklist.ps1 validate
pwsh -NoProfile -File scripts/validate-docs.ps1
```

Po testach, jeśli aplikacja działa, zweryfikuj zadanie przez MCP `wpfapp4-runtime` (`machines_control`,
`emulator_control`, `emulator_media`, zrzut ekranu) zgodnie z polem **Odbiór**. Gdy brakuje ROM-u lub aplikacji,
zapisz ograniczenie i wykonaj dostępne kontrole. Zielone testy nie zastępują odbioru w działającej maszynie.

Po zakończeniu opisz zmienione zachowanie, wyniki weryfikacji oraz to, czego nie udało się sprawdzić. Commit, push,
worktree i scalanie wykonuj tylko na wyraźną prośbę użytkownika.

## Raport po każdym zadaniu

Cztery punkty: co działa, wynik testów (liczby), czego **nie** sprawdzono, gdzie plan nie zgadzał się z kodem lub
źródłem. Po trzech nieudanych poprawkach koordynator przerywa i pyta użytkownika.

## Kolejność i zależności

Kolejność uwzględnia zależności techniczne. Brak ROM-u ogranicza odbiór systemowy, ale nie blokuje prac możliwych do
zweryfikowania testami.

| Etap | Zadania | Zależności |
|---|---|---|
| Etap | Zadania | Zależności |
|---|---|---|
| 1 | [00-wspolne.md](00-wspolne.md) S1 | brak; ułatwia diagnostykę maszyn 68000 |
| 2 | [00-wspolne.md](00-wspolne.md) S2 | przed A1 i X7 |
| 3 | [01-amiga.md](01-amiga.md) A1–A4; [02-sinclair-ql.md](02-sinclair-ql.md) Q1–Q6; [03-atari-st.md](03-atari-st.md) T1, T3, T4 | A1 wymaga S2; pozostałe mogą iść niezależnie po sprawdzeniu kodu i źródeł |
| 4 | [00-wspolne.md](00-wspolne.md) S3 i S4 | S3 przed zadaniami SCC; S4 przed T2 i X1 |
| 5 | [03-atari-st.md](03-atari-st.md) T2; [04-macintosh.md](04-macintosh.md) M1–M7; [05-x68000.md](05-x68000.md) X1–X8; [06-apple-lisa.md](06-apple-lisa.md) L1–L5 | wymagane układy wspólne: S3 i/lub S4 według oznaczeń w zadaniach |
| 6 | [07-megadrive-i-konsola.md](07-megadrive-i-konsola.md) | opcjonalne; G2 wymaga osobnej zgody zgodnie z opisem |

## Punkt startowy

Wybierz pierwsze niezakończone zadanie z tabeli, sprawdź jego zależności i aktualny stan kodu, a następnie wykonaj
reguły z sekcji „Reguły dla każdego zadania”. Nie rozpoczynaj zadania, gdy jego wymagany układ wspólny nie jest
gotowy; najpierw zaktualizuj plan, jeśli stan kodu lub źródeł różni się od założeń.
