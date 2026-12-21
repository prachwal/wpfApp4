# Sord PT-5 — podgląd danych BASIC-F

## Zakres

[Instrukcja BASIC-F, §2.06](https://www.8bity.cz/files/Sord/Sord_Basic-F_CZ.pdf#page=15) opisuje listowanie `PRT:` i `PRI:`. [Podgląd C#](../../../../src/Emulation/WpfApp4.Emu.Devices.Printers/SordPt5Parser.cs) przyjmuje hipotezę ESC K, długość little-endian i najstarszy bit u góry. Konwencję porównano z [instrukcją Epson FX-80](https://files.support.epson.com/pdf/fx80__/fx80__uv.pdf#page=168). Zgodność strumienia z tą interpretacją nie ustala budowy ani czasu pracy PT-5.

[Parser Python](../../../../scripts/sord_pt5.py) zachowuje wszystkie bajty w tokenach. Nieznane bajty pozostają nieprzypisane. Renderer rysuje wyłącznie kolumny ESC K, osobno MSB-top i LSB-top, bez wygładzania. CR i LF przesuwają kursor zgodnie z podglądem C# w jednostkach kolumn i punktów. Tekst i pozostałe bajty nie zmieniają pozycji w tym podglądzie. Ucięte nagłówki i dane powodują błąd. Współrzędne PNG zaczynają się w lewym górnym rogu grafiki, bez marginesów papieru.

## Odtworzenie

Python 3.11 i biblioteka standardowa wystarczą do renderowania. Obszar materiałów musi być poza repozytorium i wcześniej zainicjalizowany.

```powershell
python scripts/material-manifest.py init "$env:USERPROFILE\emulator-materials"
python scripts/capture-sord-pt5.py --basic <lokalny-kartridż> --workspace "$env:USERPROFILE\emulator-materials" --name pt5
python scripts/render-sord-pt5.py "$env:USERPROFILE\emulator-materials\captures\pt5-base-pri.bin" "$env:USERPROFILE\emulator-materials" pt5-base --kind emulator_capture
```

Próba MCP wymaga zbudowanej aplikacji z bieżącego repozytorium i wolnego portu 51923. Skrypt uruchamia osobną aplikację, używa tymczasowej instancji Sord M5 i zamyka ją w bloku `finally`. Zapisuje osobno źródła BASIC oraz surowe PRT/PRI z manifestami. Manifesty podają sumy źródła, programu BASIC-F i aplikacji oraz konfigurację. Wyniki nie zawierają ROM-u. Renderowanie tworzy JSONL i dwa PNG z osobnymi manifestami, bez nadpisywania plików.

## Próba MCP

Dla programów `10 REM PT5`, `10 REM PT6` i `20 REM PT5` uzyskano po 12 B PRT i 122 B PRI. Zmieniano kolejno jeden znak lub numer linii. Każdy PRI zawierał dziesięć bloków długości 8 i końcowe CR LF. Sumy SHA-256 PRI wyniosły odpowiednio

- `36923E012BFF0A9B3BE9F7ACB2FBD34E928C12EF737706C8FFA6AFF849534F89`
- `577DE870EF54567F3E5DD649FA85A526A8FCE9AE9B4EE7DC38FE6D0505E139BA`
- `D1B3D052D4C6460456935731A98A5BF52001BEFE1A7836C045E02D08E01791EA`

To ślad emulatora z lokalnego BASIC-F. Nie wykonano pomiaru fizycznego PT-5, skanu wydruku, orientacji bitów, mechanizmu ani BUSY.

## Próby kontrolowane BASIC-F

`python scripts/capture-sord-pt5.py --basic <lokalny-kartridż> --workspace <obszar> --name <nowa-nazwa> --controls` zapisuje źródła, strumienie i manifesty poza repozytorium. `--controls output` wykonuje tylko próby PRINT#. Port MCP musi być wolny. Skrypt czeka na zakończenie programu i ponawia wejście po błędzie klawiatury.

W próbie `pt5-final` porównano siedem par LIST i jedenaście par PRINT#. Zmiana A/B zmieniała ostatni glif. LIST dla 7/8/9 i 31/32 znaków wysłał po jednym bloku `ESC K 08 00` na znak i końcowe CR LF. PRINT# potwierdził te same glify A/B. Dla 255/256 znaków PRI wysłał 255/256 oddzielnych bloków po 8 kolumn oraz po trzy CR LF. PRT zawierał 255/256 liter i po trzy CR LF. Pozycje zawijania zależały od stanu kolumny wyjściowej.

CR dał CR LF w obu trybach. LF i FF dały w PRT odpowiednio `0A` i `0C`, a w PRI po jednym bloku glifu. Te próby nie wytworzyły pojedynczego bloku o szerokości 255 lub 256 kolumn. Takie długości sprawdza osobny test syntetyczny. Nie ustalono znaczenia glifów sterujących na fizycznym PT-5.

`python scripts/check-sord-pt5-controls.py <obszar>/captures pt5-final` sprawdza manifesty, wyniki i wypisuje podsumowanie JSON. Wszystkie 18 par przeszło. Porównanie MSB z C# objęło 18 strumieni PRI oraz 3 syntetyczne. Porównanie długich strumieni uwzględnia przycięcie do granic strony.

## Weryfikacja

```powershell
python -m unittest discover -s scripts -p test_sord_pt5.py
python scripts/check-sord-pt5-render.py
```

Drugie polecenie porównuje cały raster MSB z podglądem C# przy 216 DPI. Wymaga .NET 10 i zbudowanej biblioteki drukarek. Opcję `--stream` można powtarzać dla lokalnych przechwyceń. Trzy syntetyczne strumienie i trzy powyższe PRI były zgodne pikselowo po uwzględnieniu skali i marginesów C#.
