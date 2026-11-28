# T00 · Zabezpieczenie i audyt różnic

- Poziom: przygotowanie
- Zależy od: brak
- Blokada: brak

Warunek wszystkich kolejnych zadań. Nie przenosi żadnej funkcji.
Stan na 2026-11-28: `Emu.Runtime` identyczny (19/19), `Emu.Abstractions` różni się 1 plikiem; układy Z80, Atari, CPC, Kaypro i MSX mocno się rozeszły.

## Punkt odniesienia

- [x] **T00.01** (bramka) `import_verify` zielone na czystym drzewie przed pierwszym importem. — _dowód: import_verify na czystym drzewie (commit 5afd8db): build 0 ostrzeżeń, testy, checklista maszyn i strażnik ROM/fontów OK._
- [x] **T00.02** Zapisany commit bazowy i liczba testów (do porównania po każdym zadaniu). — _dowód: docs/import/audit-T00.md: commit bazowy 5afd8db, 878 testów w 17 zestawach._
- [x] **T00.03** Przez MCP aplikacji zrzuty ekranu startowego wszystkich 6 maszyn jako wzorzec regresji (poza repo). — _dowód: smoke.py: 6/6 maszyn, zrzuty obejrzane (znaki zachęty/ekrany startowe); %LOCALAPPDATA%/WpfApp4/regression/T00-baseline._

## Audyt wspólnego kodu

- [x] **T00.04** `import_drift` przejrzany; dla każdego projektu z różnicami decyzja: zostaje wersja wpfApp4 albo konkretna poprawka z wpf-app do przeniesienia jako osobne zadanie. — _dowód: Tabela decyzji w audit-T00.md: dla 13 projektów z różnicami zostaje wersja wpfApp4; braki Music.Contracts w T18. Audyt statyczny (Haiku + sprawdzenie kandydatów)._
- [x] **T00.05** Różnica w `MediaContracts.cs` (Abstractions) wyjaśniona. — _dowód: Diff MediaContracts.cs: tylko dodatkowe przeciążenie Open(fileName, data, partition) w wpfApp4._
- [x] **T00.06** Sprawdzone, czy wpf-app ma funkcje wspólnych maszyn lub muzyki (np. SAP, IMF), których tu brak; wynik dopisany do tej listy zadań. — _dowód: Dodane zadania T18-T23; braki potwierdzone przeszukaniem kodu wpfApp4 (SAP, ZXAY, tester AdLib, peryferia C64, wideo Atari, drukarka Kaypro, media, framebuffer)._
- [x] **T00.07** Spisany wzorzec nowej maszyny na przykładzie istniejącego modułu (pliki i miejsca rejestracji). — _dowód: docs/import/new-machine-pattern.md; rejestracje Atari (csproj, appsettings, slnx, Home, MCP, testy) i zachowanie ModuleLoader sprawdzone grepem._
