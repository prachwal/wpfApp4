# Uniwersalne mapowanie klawiatur — specyfikacja i checklista

## Cel
Acorn Atom jako implementacja referencyjna. Jeden silnik mapowania dla wszystkich maszyn, niezależny od WPF, MCP i sprzętowego protokołu klawiatury. Nie zastępować działających adapterów bez testów regresji. Najpierw zbadać aktualny kod, w tym niezmergowane zmiany Atom, jeśli dostępne.

## Architektura
Host WPF / MCP / klawiatura ekranowa → normalizacja zdarzeń → KeyboardMappingEngine (per instancja) → logiczne klawisze gościa → adapter sprzętowy → matryca/scancode/serial.
- [ ] KBD-01: Zinwentaryzować istniejące kontrakty, mapy, wejście tekstowe i testy wszystkich maszyn; wskazać elementy do ponownego użycia.
- [ ] KBD-02: Zdefiniować typy HostKey (stabilny identyfikator fizyczny, nie lokalizowany znak), GuestKeyId, KeyEvent (down/up, sourceId), KeyboardProfile, KeyboardBinding, KeyboardState i IEmulatedKeyboard. Rdzeń bez zależności WPF.
- [ ] KBD-03: Adaptery sprzętowe: matrix (wiersz/kolumna, polaryzacja i skanowanie w adapterze), scancode (make/break), serial/protocol (kolejka i timing). Nie narzucać matrycy wszystkim maszynom.
- [ ] KBD-04: Silnik scoped per machineId; osobny stan źródeł, reference counting klawiszy gościa, zapamiętanie mapowania z key-down do key-up, idempotencja, deterministyczna kolejność kombinacji, obsługa autorepeat zgodna ze sprzętem.
- [ ] KBD-05: ReleaseAll przy utracie focusu, odłączeniu źródła, resecie, zmianie profilu i zamknięciu instancji; nie zwalniać klawiszy należących do innych źródeł przy odłączeniu jednego źródła.

## Sama mapa klawiszy — artefakt deklaratywny
- [ ] KBD-06: Wprowadzić wersjonowany JSON Schema i pliki profili per maszyna/wariant; oddzielić katalog fizycznych klawiszy gościa, mapę host→guest i mapę znak→sekwencja. Każdy klawisz ma stabilne id, etykietę, opcjonalne legendy, pozycję/rozmiar dla UI, typ (momentary/toggle), adres sprzętowy lub kod protokołu oraz źródło dokumentacji.
- [ ] KBD-07: Dostarczyć kompletną mapę Acorn Atom: A–Z, 0–9, spacja, RETURN, SHIFT, CTRL, BREAK, klawisze interpunkcyjne i wszystkie pozostałe fizyczne klawisze potwierdzone dokumentacją. Zweryfikować każdy wiersz/kolumnę, polaryzację, klawisze współdzielone i specjalne sygnały na podstawie schematu sprzętu i ROM-u. Nie wymyślać współrzędnych.
- [ ] KBD-08: Wygenerować czytelną tabelę mapy (host, guest, modyfikatory, row/column lub kod, uwagi, źródło) oraz graficzny układ klawiatury z tego samego katalogu. Uwzględnić różnice UK/US/PL i znaki niedostępne w gościu.
- [ ] KBD-09: Domyślny profil fizyczny oraz opcjonalny profil symboliczny; jawne kombinacje i priorytety, brak cichego fallbacku. Walidacja nieznanych id, konfliktów, zakresów adresów, duplikatów i nieosiągalnych klawiszy; celowe aliasy oznaczać jawnie.
- [ ] KBD-10: Nadpisania użytkownika przechowywać poza repo, osobno per profil; import/export, reset do domyślnych, walidacja przed atomowym zastosowaniem, migracja schemaVersion.

Przykład formatu (wartości sprzętowe wyłącznie ilustracyjne, NIE mapa Atom):
```json
{
  "schemaVersion": 1,
  "machineId": "example",
  "profileId": "physical-default",
  "guestKeys": [
    {"id":"A","label":"A","hardware":{"kind":"matrix","row":0,"column":0}},
    {"id":"SHIFT","label":"Shift","hardware":{"kind":"matrix","row":1,"column":0}}
  ],
  "bindings": [{"hostKey":"KeyA","modifiers":[],"guestKeys":["A"]}],
  "textBindings": [{"text":"A","guestKeys":["SHIFT","A"]}]
}
```
Format docelowy dopasować do istniejących kontraktów; przykład nie przesądza rzeczywistych adresów ani zachowania SHIFT.

## Integracja WPF i MCP
- [ ] KBD-11: WPF adapter zdarzeń fizycznych, focus i przechwytywanie skrótów; ekranowa klawiatura generowana z katalogu, podświetlanie rzeczywistego stanu, edytor mapowania z wykrywaniem konfliktów.
- [ ] KBD-12: MCP (jedno narzędzie z akcjami lub spójny zestaw zgodny z repo): layout, mapping_get, mapping_validate, mapping_set/reset, press, release, state, release_all, type_text. Wszystkie operacje per machineId; odczyt nie tworzy instancji; schematy publikowane przez tools/list.
- [ ] KBD-13: Rozróżnić fizyczne naciśnięcie klawisza gościa od translacji hosta i wpisywania tekstu. Tekst jako sekwencje z timingiem w cyklach lub jawnie określonych jednostkach, raport nieobsługiwanych znaków, timeout i anulowanie. Zachować kompatybilność send_text.
- [ ] KBD-14: Diagnostyka: aktywne klawisze, źródła, efektywna mapa, stan matrycy lub kolejki protokołu, ostatnie zdarzenia z cyklem; ograniczony bufor i paginacja.

## Testy i migracja
- [ ] KBD-15: Testy schematu, kompletności mapy Atom i zgodności z dokumentacją; test każdego fizycznego klawisza, modyfikatorów, kombinacji, release i specjalnych sygnałów.
- [ ] KBD-16: Testy silnika: wiele źródeł, aliasy, autorepeat, zmiana modyfikatorów w trakcie przytrzymania, focus loss, reset, izolacja instancji, niepoprawne profile.
- [ ] KBD-17: Testy adapterów sprzętowych i MCP: odczyt stanu bez skutków ubocznych, poprawność make/break lub matrycy, błędne argumenty, zgodność tools/list i tools/call.
- [ ] KBD-18: Live Atom: boot, wpisanie programu BASIC, RUN, edycja, znaki specjalne, BREAK, porównanie WPF/MCP/klawiatury ekranowej; zapisać wyniki i screenshot. Brak ROM-u = skipped, nie pass.
- [ ] KBD-19: Przenieść co najmniej jedną inną maszynę matrycową (np. C64/ZX) i jedną niematrycową (np. PC); udowodnić ponowne użycie silnika bez specjalnych warunków per maszyna w jego rdzeniu.
- [ ] KBD-20: Plan migracji pozostałych maszyn z macierzą pokrycia, build/test całej solucji, regresja wejścia, aktualizacja AGENTS.md, dokumentacji MCP i checklisty możliwości.

## Definition of Done
Każdy checkbox odhaczać z dowodem (commit, test, źródło sprzętowe lub wynik runtime). Kompletna mapa Atom jest obowiązkowym osobnym artefaktem JSON oraz tabelą MD, nie tylko kodem switch. Współrzędne rzeczywistej matrycy wymagają weryfikacji; nie uznawać przykładu za dane sprzętowe. Nie dodawać ROM-ów do repozytorium. Zachować istniejące zachowanie maszyn i nie osłabiać testów.
