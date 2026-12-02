# T19 · Tester AdLib (OPL2)

Co zrobiono w `wpfApp4`:

- **T19.01 Klawiatura i 9 głosów**: `Modules.Music/Controls/PianoKeyboard.cs` (klawiatura z klawiszy komputera i myszy, obsługa klawiszy w samej kontrolce, bez code-behind). Rdzeń `AdLibSynth` (9 głosów, przydział nut) bez zmian; dodano tylko odczyt `VoiceNote` do podglądu.
- **T19.02 Presety i operatorzy**: `ViewModels/AdLibTesterViewModel.cs` (`AdLibOperatorViewModel`, presety z `AdLibSynth.Presets`, walidacja zakresów rejestrów).
- **T19.03 MCP**: kontrakt `IAdLibTesterController` i typy stanu w `WpfApp4.Abstractions/Services/AdLibTesterContracts.cs`; narzędzie `adlib_tester` (akcje w schemacie, presety i głosy w `state`).
- **T19.04 MVVM**: widok `Views/AdLibTesterView.xaml` (bez logiki w `.xaml.cs`), `DynamicResource`, napisy `AdLib_*` i `Nav_AdLibTester` w `Strings.resx` i `Strings.pl.resx`. Osobna pozycja nawigacji „Tester AdLib” w module Music. Testy: `tests/Modules/WpfApp4.Modules.Music.Tests/AdLibTesterViewModelTests.cs`, `tests/Emulation/WpfApp4.Emu.Music.AdLib.Tests` (częstotliwość A4 = F-num 0x244, blok 4).

Wyjście audio: `WinMmAdLibAudioOutput` (osobny strumień WinMM, start przy wejściu na zakładkę, stop przy wyjściu).

Nie zrobiono:

- Wykrywanie braku urządzenia audio: `WinMmMusicStreamPlayer` nie zgłasza błędu otwarcia, więc komunikat „brak urządzenia” nie pojawi się.
- T19.05 (checklista maszyn): zadanie nie dotyczy maszyny, więc pominięte.
- T19.06, T19.07, T19.08 (bramka importu, regresja zrzutów, commit): poza zakresem tego etapu.
