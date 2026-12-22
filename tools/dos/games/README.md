# Launchery gier DOS

## Cel i stan

Obowiązujące źródła launcherów dla gier obecnych na lokalnych obrazach HDD. Repozytorium nie zawiera gier ani obrazów. Instalator zapisuje wyłącznie nowy obraz.

## Użycie

```powershell
python tools/dos/games/install.py --help
python tools/dos/games/install.py ..\wpf-app\images\ibm-pc-5150\freedos-games-hdd-20mb.img artifacts\games-test.img
```

Zamontuj kopię jako C: i przejdź do `C:\GAMES`. `MENU` wyświetla nazwy gier, a `GHELP` podaje obsługiwane tryby. Argumenty są opcjonalne i zapisuje się je wielkimi literami, na przykład `MI2 EGA SB` lub `ANOTHER VGA ADLIB`. `AUTO` pozostawia wybór programowi. Ustawienie argumentów nie zmienia sprzętu emulatora. Wybór `SB` ustawia `BLASTER=A220 I5 D1 T3` w bieżącym środowisku DOS. Te same parametry mają presety Sound Blaster.

W konfiguratorze PC wybierz jeden z presetów `pc5150-games-cga`, `pc5150-games-ega`, `at-games-vga` lub wariant z końcówką `-adlib` albo `-sb`. Wariant bez końcówki korzysta z głośnika PC. Presety wskazują lokalne obrazy FreeDOS tylko do odczytu. Aby zapisywać stany gry i ustawienia, zamontuj własną kopię obrazu jako zapisywalny HDD. EGA wymaga lokalnego ROM karty, VGA lokalnego ROM VGA. Nazwy i dostępność obrazów zależą od lokalnej instalacji.

Lokalny Prince of Persia 1.3 zgłosił brak wybranego trybu grafiki mimo argumentów wiersza poleceń. Uruchom `POP SETUP`, wybierz grafikę i dźwięk oraz zapisz konfigurację przed uruchomieniem gry. Skuteczność nadpisywania ustawień argumentami po zapisaniu konfiguracji pozostaje niezweryfikowana.

## Obsługiwane tryby

| Gra | Grafika | Dźwięk |
| --- | --- | --- |
| POP, POP4D | CGA, EGA, VGA | SPK, ADLIB, SB przez argumenty wersji 1.3 i pochodnej |
| MI2 | EGA, VGA | SPK, ADLIB, SB przez argumenty |
| ANOTHER | EGA, VGA | SPK, ADLIB, SB przez argumenty |
| LEMMINGS | CGA, EGA, VGA | SPK wyłącza autodetekcję kart. ADLIB i SB korzystają z autodetekcji gry |
| KEEN1, DEFENDER | EGA | SPK |
| TESTDRV, TETRIS | CGA, EGA | SPK |
| WOLF3D, POP2 | VGA | Wybór w menu OPTIONS lub programie SETUP dla POP2 |

Warianty POP2 i POP4D są instalowane tylko wtedy, gdy ich katalogi znajdują się na obrazie. Wybór karty w menu WOLF3D i SETUP POP2 pozostaje w gestii użytkownika. Przy LEMMINGS wybór ADLIB lub SB wymaga odpowiedniej karty w emulatorze i nie wymusza konkretnego sterownika. Dla gier bez trybu CGA launcher odrzuca ten wybór. Wymagania CPU i pamięci nadal obowiązują, w szczególności MI2 wymaga co najmniej 286. Kopie gier mogą różnić się wersjami.

## Źródła parametrów

- [Prince of Persia](https://popuw.com/parameters.html) i [DOS Days](https://dosdays.co.uk/topics/Games/game_prince.php)
- [Monkey Island 2](https://www.dosdays.co.uk/topics/Games/game_monkey2.php)
- [Another World, karta referencyjna](https://www.bestoldgames.net/download/games/another-world/another-world-refcard.pdf)
- [Lemmings, instrukcja](https://www.lakora.us/lemmings/dox/) i [opis plików wykonywalnych](https://dosdays.co.uk/topics/Games/game_lemmings.php)
- [Tetris, instrukcja](https://www.bestoldgames.net/tetris/extras/dos-manual)
- [Wolfenstein 3D, instrukcja](https://www.retrogames.cz/manualy/DOS/Wolfenstein_3D_-_Manual_-_PC.pdf)

Pozostałe nazwy plików wykonywalnych pochodzą z odczytu katalogów lokalnych obrazów. Instalator nie pobiera ani nie rozpowszechnia gier.

## Dodatkowe gry użytkownika

Opcjonalny parametr `--extra` przyjmuje katalog z plikiem `games.json` i
podkatalogiem dla każdego identyfikatora. Umieść tam własne pliki DOS, na przykład
`INDY/INDY.EXE` i pozostałe pliki gry. Przykładowy manifest ma postać

```json
[
  {"id": "INDY", "executable": "INDY.EXE", "arguments": []}
]
```

Identyfikatory są unikalne, zapisane wielkimi literami i mają do 8 znaków.
Nazwy plików i katalogów muszą mieścić się w formacie DOS 8.3. Wskazany program
EXE, COM lub BAT musi znajdować się w katalogu gry. Argumenty są opcjonalne.
Instalator tworzy `C:\GAMES\INDY.BAT` na nowej kopii obrazu i odrzuca kolizje
nazw. Nie dobiera automatycznie parametrów grafiki ani dźwięku.

```powershell
python tools/dos/games/install.py source.img artifacts/extra-games.img --extra C:\local\extra
```

Do prób L4 przygotuj lokalny plik `assets.json` z polami `profile`, `bios`,
`hardDisk` i w razie potrzeby `videoRom`, `xtIdeRom`, `timing`,
`bootPrompt`, `bootCycles`. Ścieżki są względne wobec tego pliku. Wskaż
nowo utworzony obraz jako `hardDisk`.

```powershell
python tools/dos/games/extra_scenarios.py --extra C:\local\extra --assets C:\local\assets.json --output artifacts/extra-scenarios
dotnet tools/profile-verify/bin/Release/net10.0/profile-verify.dll game --scenario artifacts/extra-scenarios/INDY.json --output artifacts/indy-run
```

Opcjonalne `expectedText` w manifeście sprawdza tekst końcowego ekranu
tekstowego. Bez niego scenariusz zapisuje obserwację i zrzut po określonej
liczbie cykli (`--cycles`), bez potwierdzania rozgrywki. Dla gier graficznych
dobierz kroki klawiatury i oczekiwania w scenariuszu według
[dokumentacji L4](../../profile-verify/game-runner.md).

W przeglądzie lokalnych obrazów nie potwierdzono kopii Indiana Jones,
Test Drive III, Wing Commander ani Wings of Fury. Próbę instalacji i L4
zweryfikowano na syntetycznym programie DOS, także przez porównanie baseline.
Brak materiału nie jest wynikiem testu emulacji tych gier.
