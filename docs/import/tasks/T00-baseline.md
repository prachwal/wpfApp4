# T00 · Zabezpieczenie i audyt różnic

- Poziom: przygotowanie
- Zależy od: brak
- Blokada: brak

Warunek wszystkich kolejnych zadań. Nie przenosi żadnej funkcji.
Stan na 2026-11-28: `Emu.Runtime` identyczny (19/19), `Emu.Abstractions` różni się 1 plikiem; układy Z80, Atari, CPC, Kaypro i MSX mocno się rozeszły.

## Punkt odniesienia

- [ ] **T00.01** (bramka) `import_verify` zielone na czystym drzewie przed pierwszym importem.
- [ ] **T00.02** Zapisany commit bazowy i liczba testów (do porównania po każdym zadaniu).
- [ ] **T00.03** Przez MCP aplikacji zrzuty ekranu startowego wszystkich 6 maszyn jako wzorzec regresji (poza repo).

## Audyt wspólnego kodu

- [ ] **T00.04** `import_drift` przejrzany; dla każdego projektu z różnicami decyzja: zostaje wersja wpfApp4 albo konkretna poprawka z wpf-app do przeniesienia jako osobne zadanie.
- [ ] **T00.05** Różnica w `MediaContracts.cs` (Abstractions) wyjaśniona.
- [ ] **T00.06** Sprawdzone, czy wpf-app ma funkcje wspólnych maszyn lub muzyki (np. SAP, IMF), których tu brak; wynik dopisany do tej listy zadań.
- [ ] **T00.07** Spisany wzorzec nowej maszyny na przykładzie istniejącego modułu (pliki i miejsca rejestracji).
