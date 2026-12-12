# Standard dokumentacji

Dokument ma odpowiadać na jedno pytanie i mieć jednego właściciela tematu. Nie kopiuj pełnych opisów zachowania z kodu ani z innych dokumentów; linkuj do źródła, które jest utrzymywane jako nadrzędne.

## Układ dokumentu

Użyj sekcji, które pasują do rodzaju materiału:

1. **Cel i zakres** — co opisuje dokument oraz czego nie obejmuje.
2. **Stan** — jedna z wartości `obowiązuje`, `projekt`, `plan` albo `archiwalny`; dla planu dodaj `Aktualizacja: YYYY-MM-DD`.
3. **Zachowanie lub decyzje** — fakty potwierdzone kodem, testem albo wskazanym źródłem.
4. **Obsługa i ograniczenia** — kroki użytkownika, wymagane zgody, odmowy i znane luki.
5. **MCP** — nazwa narzędzia i akcje, jeśli funkcja jest sterowana lub obserwowalna przez MCP; w przeciwnym razie opisz powód.
6. **Powiązane materiały** — linki względne do roadmapy, projektu lub planu.

Pominięte sekcje nie trzeba dodawać na siłę. W dokumentach planistycznych zamień „Zachowanie” na kryteria ukończenia i status zadań.

## Język i odnośniki

- Pisz po polsku, gdy odbiorcą jest zespół projektu; nazwy API, narzędzi MCP i identyfikatory pozostaw w oryginalnej pisowni.
- Nazwy plików zapisuj małymi literami, w `kebab-case`; standardowy wyjątek to `README.md`. Datę `YYYY-MM-DD-` dodawaj do planu lub specyfikacji, gdy jest dokumentem konkretnej inicjatywy.
- Katalog tematyczny może mieć własny `README.md` jako indeks. Nie twórz drugiej kopii głównego indeksu ani aliasu dokumentu; jeśli stary odnośnik trzeba zachować, strona ma jedynie przekierować do źródła nadrzędnego.
- Rozróżniaj stan zaimplementowany od planowanego. Nie oznaczaj funkcji jako gotowej bez wskazania kodu lub testu.
- Używaj linków względnych i aktualizuj je przy przenoszeniu pliku.
- Dla faktów szybko zmieniających się wskaż plik kodu lub kontrakt będący źródłem prawdy.
- Plany i specyfikacje trzymaj odpowiednio w `plans/` i `specs/` pod właściwym obszarem; dokumenty opisujące aktualnie działającą funkcję trzymaj w katalogu tematycznym.
- Każdy fakt i temat powinien mieć jeden dokument nadrzędny. Inne dokumenty podają krótkie podsumowanie potrzebne w ich kontekście i linkują do źródła; nie kopiują jego tabel, instrukcji ani pełnego opisu.
- Każdy produkcyjny projekt w `src/` musi być wpisany w [indeks projektów](project-index.md) i wskazywać dokument nadrzędny swojej domeny. Nie dodawaj `README.md` do projektu wyłącznie po to, by powtórzyć opis z dokumentu domenowego. Projekty testowe są dokumentowane razem z testowanym projektem.

## Utrzymanie dokumentacji

1. Zmiana funkcji wymaga aktualizacji jej dokumentu w tym samym PR co kod. Zaktualizuj opis, ograniczenia i instrukcję MCP, jeśli zmieniają się zachowanie, zgoda użytkownika lub dostępne akcje.
2. Zmiana architektury aktualizuje `architecture.md`; zmiana maszyny aktualizuje checklistę możliwości i roadmapę zgodnie z `src/Emulation/AGENTS.md`.
3. Każdy nowy dokument dodaj do indeksu najbliższego obszaru i do `docs/README.md`, jeśli jest punktem wejścia dla całego projektu. Przed przenosinami wyszukaj odnośniki do starej ścieżki, zaktualizuj je i uruchom walidator.
4. Plany mają krótki status i datę aktualizacji. Po wdrożeniu oznacz plan jako zakończony i dodaj odnośnik do dokumentacji działającej funkcji; plan zastąpiony oznacz jako archiwalny.
5. Dokumenty obowiązujące nie dostają daty ważności bez potrzeby. Weryfikuj opis względem kodu, kontraktu lub testu przy każdej zmianie, zamiast utrzymywać kopię szczegółów implementacyjnych.
6. Macierz MCP aktualizuje się w tym samym PR, gdy zmienia się nazwa narzędzia, schemat, zakres sterowania lub obserwowalność. Pokrycie oznacza narzędzie dostępne w `tools/list`, nie sam handler `tools/call`.

Walidacja lokalna i w CI:

```powershell
pwsh -NoProfile -File scripts/validate-docs.ps1
```

Walidator sprawdza wymagane linki indeksu, względne cele linków Markdown i odwołania do usuniętych katalogów. Nie zastępuje przeglądu merytorycznego ani kontroli kotwic nagłówków.

## Minimalny szablon

```markdown
# Tytuł

## Cel i zakres

## Stan

## Opis

## Ograniczenia

## MCP

## Powiązane materiały
```
