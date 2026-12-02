# T18 · Odtwarzacz muzyki: brakujące formaty i pętla

- Poziom: łatwe, SAP trudne
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`Emulation/Music/WpfApp.Emu.Music`: `Ay/AyFormat.cs` (ok. 240 linii), `Sap/SapFormat.cs` (ok. 390 linii).

## Funkcje

- [x] **T18.01** Czytelny komunikat z powodem dla rozpoznawanych, nieobsługiwanych rozszerzeń (SNDH, MUS, STR, AKS, ASC, SQT, PSC, PT1, STP). — _dowód: Dziewięć rozszerzeń (SNDH, MUS, STR, AKS, ASC, SQT, PSC, PT1, STP) mapowane na napisy Music_Unsupported_* en/pl; test LoadTrackBytes_ExplainsRecognisedButUnsupportedExtension; w aplikacji TUNE.RAD daje komunikat o nieobsługiwanym formacie._
- [x] **T18.02** Zapętlanie utworu. — _dowód: Przełącznik IsLooping (MusicLoopButton) i music_control loop; test zapętlenia (Restarts); w aplikacji action loop enabled=true daje isLooping=true._
- [x] **T18.03** Format ZXAY `.ay` (Z80 i AY z wpfApp4) z testami na uszkodzonych plikach. — _dowód: AyFormat (ZXAY) na CpuZ80 i Ay38910 z wpfApp4; 10 testów, w tym obcięcie w każdym miejscu i losowe uszkodzenia; brak lokalnych plików .ay (testy na plikach syntetycznych)._
- [x] **T18.04** Format SAP: najpierw decyzja, czy POKEY z projektu Atari wydzielić do wspólnej biblioteki (bez duplikowania układu). — _dowód: Decyzja: POKEY wydzielony do Emu.Devices.Pokey (bez zmian zachowania, Atari 58/58 zielone), SapFormat na wspólnym POKEY i Cpu6502; 15 testów na plikach syntetycznych; w aplikacji tone.sap ładuje się i gra przez music_control._

## Zamknięcie

- [x] **T18.05** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`. — _dowód: Kontrakt IMusicPlaybackController w WpfApp4.Abstractions i narzędzie music_control (state, load, play, stop, loop…) sprawdzone w działającej aplikacji dla SAP, SID, IMF; state zwraca supportedExtensions._
- [x] **T18.06** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów. — _dowód: ToggleButton w XAML bez code-behind, napisy en-US i pl-PL, testy ViewModelu (zapętlenie, komunikat, GetState); WpfApp4.Tests 190/190._
- [ ] **T18.07** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny.
- [ ] **T18.08** (bramka) `import_verify` zielone na końcowym stanie.
- [ ] **T18.09** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00.
- [ ] **T18.10** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`.

## Dodane w trakcie

- [x] **T18.11** `MusicFormatRegistry.FindFormat`: wyjątek z jednego `Probe` nie przerywa wyboru formatu. — _dowód: FindFormat łapie wyjątek z Probe i idzie dalej; test z rzucającym Probe w Emu.Music.Contracts.Tests._
