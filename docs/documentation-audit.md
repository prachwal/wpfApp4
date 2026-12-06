# Audyt i plan porządkowania dokumentacji

## Zakres obecny

Audyt obejmuje 85 plików w `docs/`: 26 bezpośrednio w obszarze emulacji i 9 w jego podkatalogach planów, 38 w obszarze migracji oraz 8 planów i specyfikacji rozwoju. Pozostałe pliki to mapa architektury, indeks, standard i macierz MCP.

| Obszar | Co już opisuje | Ocena |
|---|---|---|
| Architektura | Warstwy, projekty, maszyny i ważne mechanizmy wspólne | Jest jeden główny punkt wejścia, ale opis ma charakter mapy technicznej, nie przewodnika dla nowego użytkownika. |
| Emulacja | Roadmapa i checklisty możliwości, modele maszyn, sprzęt PC, nośniki, drukarki, sieć, port szeregowy i rozszerzenia | Najszerszy obszar; część dokumentów opisuje stan, część projektuje przyszłe funkcje. Rozdzielone plany drukarek i plany rozwoju. |
| Import | Audyt źródła, wzorzec nowej maszyny, etapy i zadania T00–T23 | Szczegółowa historia migracji; należy traktować jako rejestr procesu, nie główną dokumentację produktu. |
| Rozwój | Datowane specyfikacje i plany implementacji | Wspólny katalog `development/plans` i `development/specs`; statusy w starych planach mogą wymagać odświeżenia. |
| MCP | Dotąd opisy rozproszone w AGENTS i dokumentach funkcji | Dodana macierz wskazuje pokrycie, zgody użytkownika oraz trzy handlery nieogłaszane przez `tools/list`. |

## Docelowa struktura

```text
docs/
  README.md                    # główny indeks i mapa obszarów
  architecture.md              # mapa techniczna projektu
  documentation-standard.md    # wspólny wzorzec treści
  documentation-audit.md       # stan i kolejne braki do uzupełnienia
  mcp-coverage.md               # mapa funkcji ↔ MCP i ograniczenia
  emulation/                    # działające funkcje, urządzenia, roadmapa
    plans/                      # plany w obrębie emulacji, np. printers/
  import/                       # rejestr audytu i migracji z poprzedniego repo
  development/                  # plany i specyfikacje międzyobszarowe
    plans/
    specs/
```

Ten podział porządkuje materiały według ich przeznaczenia. Dokumentacja istniejącej funkcji pozostaje przy temacie; plany trafiają do wspólnych katalogów planów.

## Kolejność dalszych uzupełnień

1. **Start dla użytkownika** — wymagania, uruchomienie, dodanie maszyny, wybór profilu i obsługa typowych nośników.
2. **Przewodnik deweloperski** — konfiguracja środowiska, build/test, układ modułu, dodawanie widoku i procedura weryfikacji MCP. Część zasad jest dziś tylko w `AGENTS.md`.
3. **Przewodnik narzędzi MCP** — aktualny katalog nazw i akcji, przykładowe wywołania, ograniczenia zgód oraz wskazanie narzędzi odkrywanych przez `tools/list`. Docelowo generować lub walidować go względem schematów serwera, aby uniknąć rozjazdu.
4. **Przegląd stanu planów** — oznaczyć plany zakończone, aktywne lub zastąpione i linkować je z dokumentacji działającej funkcji.
5. **Konwencja statusu i źródeł** — przy pierwszej edycji dokumentów emulacji dopisać status oraz plik/kontrakt potwierdzający zachowanie; nie robić masowej edycji treści bez weryfikacji.

## Zasada porządkowania

Nowa dokumentacja trafia do istniejącego obszaru i linkowana jest z jego strony wejściowej. Nowy katalog tworzymy dopiero, gdy istnieje kilka dokumentów tego samego rodzaju. Przy przenosinach aktualizujemy odnośniki względne i weryfikujemy je skryptem lub kontrolą linków.
