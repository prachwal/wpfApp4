# Diagnostyka X68000

## Sygnały CRTC

Test zapisuje zmiany GPIP4 (V-DISP), GPIP6 (raster) i GPIP7 (H-SYNC)
w cyklach CPU 10 MHz. Używa rejestrów standardowego trybu tekstowego oraz
R9 = 200. Wartości R0–R9 wynoszą kolejno 137, 14, 28, 124, 567, 5, 40,
552, 27, 200, a R20 = 0. Początek pomiaru odpowiada fazie 0, linii 0.

```powershell
$env:WPFAPP_X68000_CRTC_TRACE = 'C:\captures\emulator.csv'
dotnet test tests/Emulation/WpfApp4.Emu.Machines.X68000.Tests --filter FullyQualifiedName~X68000CrtcTraceTests
Remove-Item Env:\WPFAPP_X68000_CRTC_TRACE
python tools/diagnostics/x68000/compare_crtc.py C:\captures\emulator.csv C:\captures\hardware.csv --tolerance 1
```

Zarejestruj te same ustawienia na sprzęcie analizatorem logicznym. Eksport CSV
powinien zawierać nagłówek `cycle,gpip4,gpip6,gpip7`, poziomy 0/1 i cykl 0.
Zapisz każdą zmianę oraz końcową próbkę. Przelicz czas na cykle 10 MHz i wyrównaj
fazę do początku linii 0. Tolerancja jest wyrażona w cyklach CPU. Zachowaj model
urządzenia, ustawienia i surowy zapis analizatora. Porównanie sprawdza liczbę,
kierunek i czas zboczy każdego pinu. Wymaga rzeczywistego pomiaru sprzętu.

## Porównanie audio

Uruchom ten sam program i ustawienia YM2151/ADPCM na sprzęcie i w emulatorze. Nagraj wyjście emulatora do WAV oraz wyjście liniowe sprzętu. Zachowaj program, ustawienia miksera, model sprzętu i surowe nagrania. Dla pomiaru strojenia użyj pojedynczego, długiego tonu bez modulacji. Dla pomiaru przebiegu użyj także ataku, wybrzmienia i osobnych kanałów stereo.

Przygotuj pliki PCM 16-bit o tej samej częstotliwości próbkowania i liczbie kanałów. Przytnij je do tego samego fragmentu programu. Następnie wykonaj

```powershell
python tools/diagnostics/x68000/compare_audio.py emulator.wav hardware.wav --max-lag-ms 20
```

Narzędzie podaje opóźnienie, korelację i błąd RMS dla każdego kanału. Podaje też składową stałą, RMS po odjęciu średniej i częstotliwość oszacowaną z przejść przez średnią. Częstotliwość jest miarodajna dla pojedynczego tonu. Dla przebiegów okresowych opóźnienie może być niejednoznaczne. Wzmocnienie toru analogowego wpływa na RMS i korelację należy interpretować z uwzględnieniem filtrów i szumu. Skrypt nie koryguje dryfu zegarów. Wyniki syntetyczne sprawdza `python -B -m unittest discover -s tools/diagnostics/x68000`.

Opcja `--windows 4` wyznacza opóźnienie w czterech fragmentach oraz nachylenie
opóźnienia w ppm. Dodatnia wartość oznacza narastające opóźnienie nagrania.
Użyj sygnału nieokresowego lub sprawdź jednoznaczność korelacji w każdym fragmencie.

Próbę stereo YM2151 wygenerujesz poleceniami

```powershell
$env:WPFAPP_X68000_AUDIO_PROBE = (Join-Path (Get-Location) 'obj/x68000-opm-probe.wav')
dotnet test tests/Emulation/WpfApp4.Emu.Machines.X68000.Tests --filter FullyQualifiedName~X68000AudioProbeTests
Remove-Item Env:\WPFAPP_X68000_AUDIO_PROBE
```

Na sprzęcie zapisz kolejno rejestry YM2151 `20=47`, `28=4A`, `30=00`,
`40=01`, `60=20`, `80=1F`, `A0=00`, `C0=00`, `E0=0F`, `08=08`
(adres `E90001`, dane `E90003`, wartości szesnastkowe). Po 100 ms zapisz
`20=87`, po kolejnych 100 ms `08=00`. Nagraj co najmniej 100 ms wybrzmienia.
Przed każdym zapisem sprawdzaj BUSY. Porównaj nagranie z WAV po wyrównaniu
początku dźwięku. Próba obejmuje strojenie i panoramę; pozostałe algorytmy FM
oraz ADPCM wymagają osobnych nagrań.

Test `MdfourierChannelPairsProduceStereoAndRelease` sprawdza cztery pary kanałów
z ustawieniami rejestrów z [MDFourier dla X68000](https://github.com/ArtemioUrbina/mdf-x68000).
Na sprzęcie można uruchomić tę samą próbę MDFourier i porównać nagrania.
Test potwierdza obecność sygnału i wybrzmienie w emulatorze. Pełny przebieg
nut i zgodność widma ze sprzętem pozostają do sprawdzenia.
