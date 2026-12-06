# Wspólna baza maszyn — etap 1: cykl życia i dźwięk

## Po co
Cel końcowy: maszyny pracują w tle, a kafelki na stronie startowej pokazują ich stan i mają menu do zarządzania. Warunek właściciela: **wszystkie 13 maszyn korzysta z jednej logiki bazowej.**

## Etapy
1. **Ten dokument:** jedna baza cyklu życia (zasilanie, start, pauza, nawigacja, wątek, pętla, zamykanie) i jeden odtwarzacz WinMM.
2. Wspólny ekran i zrzuty, potem zapisy stanu, profile i debugger.
3. Praca w tle i dźwięk w tle (decyzja o dźwięku jest otwarta).
4. Kropki stanu i menu na stronie startowej.

## Stan wykonania
- Etap 1: wykonany. Etap 3 (praca w tle; dźwięk tylko maszyny na ekranie) i etap 4 (kropki i menu): wykonane.
- Etap 2: wykonany — ekran i zrzuty, nagrywanie WAV, debugger i przebieg zapisów stanu są w bazie. Profile mają różne
  typy w każdej maszynie, więc wspólne jest tylko wyszukanie po identyfikatorze (`FindProfile`). Reset, telemetria,
  nośniki i peryferia zostały w maszynach.
- Dozwolone zmiany zachowania w etapie 2: C64 i CPC pokazują błąd pliku WAV zamiast się wysypać; każde okno zapisu WAV
  ma `DefaultExt=".wav"`.

## Cele i nie-cele
- Cel: zachowanie aplikacji **bez zmian**. To refaktor.
- Cel: o tym, co dzieje się przy wyjściu z widoku, decyduje jedno miejsce (`MachineViewModelBase.OnNavigatedFrom`).
- Nie-cel: praca w tle, zmiany XAML, nowe funkcje, ujednolicanie telemetrii, resetu, zapisów stanu i debuggera.
- Anty-cel: spłaszczenie różnic sprzętowych. Okres klatki wynika z zegara i liczby cykli danej maszyny; C64 zachowuje szybki rozruch; ZX zapisuje Microdrive przy wyłączaniu.

## Rozważone podejścia
- **A. Sam cykl życia.** Najmniejsze ryzyko; reszta zostaje zdublowana.
- **B. Wszystko wspólne, etapami (wybrane).** Spełnia warunek w całości; po każdym kroku build i testy.
- **C. Wszystko naraz.** Trudno namierzyć błąd.

## Projekt etapu 1
`MachineViewModelBase : ViewModelBase, IDisposable` w `WpfApp4.Abstractions` ma właściwości `IsPoweredOn` i `IsRunning`, wątek emulacji, timer prezentacji i polecenia zasilania i pauzy. Maszyna dostarcza krok klatki, jej okres i zaczepy. `RasterMachineViewModel` dziedziczy z bazy, więc 7 maszyn przechodzi razem z nim. `WinMmAudioStreamPlayer` trafia do `WpfApp4.Abstractions`; sześć kopii znika.
