# Konfiguracje maszyn

## Cel i stan

Obowiązujący opis rdzenia konfiguracji płyt i wyboru ROM-ów.
Katalogi kart PC oraz mapowanie sprzętu opisuje
[specyfikacja kart](specs/2026-12-02-card-resource-layer-design.md).

## Płyty i parametry

`BoardSpec` zawiera gniazda, pamięć, zegary, `parameters` i `romSets`.
`BoardCatalog.ParseBoard` odczytuje sekcję `board` dokumentu JSON, a
`SerializeBoard` zapisuje ją w tym samym formacie. Katalog udostępnia
`IBoardCatalog`. Płyta IBM 5150 jest osadzonym zasobem JSON ładowanym przez
katalog PC; pozostałe płyty PC są zdefiniowane w kodzie. Parser ogranicza
rozmiar i głębokość dokumentu oraz odrzuca powtórzone pola.

Parametr ma klucz, rodzaj, wartość domyślną i opcje. Parametr rodzaju
`RomSet` wybiera identyfikator z `romSets`. Parametr plikowy dopuszcza
ścieżki względne pasujące do katalogu i wzorca. Konfiguracja użytkownika
przechowuje wybór w `parameters`; zapis i odczyt obsługuje `ConfigurationFile`.
RAM i zegar są również parametrami płyty, odpowiednio `ram` (KB) i
`clock` (Hz). Ich dozwolone wartości pochodzą z list płyty. Brak wyboru
oznacza wartość domyślną płyty. Edytor i `machine_configure` używają dla
nich tej samej operacji `parameter` co dla pozostałych parametrów.

Plik konfiguracji nie zawiera pola `schema` ani osobnych pól `ramKb`
i `clockHz`. Odczyt odrzuca te pola. Obrazy nośników pozostają w
konfiguracji, w ustawieniach urządzeń podłączonych do złączy.
Przykład wyboru to `"parameters": {"ram": "64", "clock": "3000000"}`.
Starsze pliki nie są automatycznie migrowane.

Weryfikacja wbudowanego MCP w buildzie Debug potwierdziła zmianę parametru
`clock` CP/M z 4000000 na 3000000 Hz oraz odrzucenie wartości 123.
Zrzut Konfiguratora potwierdził wyświetlenie pamięci w sekcji parametrów.

## Generic PC 386

Konfigurator i `machine_configure load` wybierają `generic-pc-386` przez
`presetId`. Procesor 80386 jest parametrem płyty, a obecność 80387 wynika
z karty `coprocessor`. VGA, kontroler i nośniki są częścią konfiguracji
kart i złączy. `select_profile` wybiera osobne profile podstawowe, w tym
`pc386-vga`, który nie zawiera domyślnie koprocesora.

## Zestawy ROM

Zestaw zawiera identyfikator, etykietę i role plików. Każda rola ma listę
alternatywnych ścieżek względem katalogu ROM. Wystarczy jeden istniejący plik
dla każdej roli. `RomSetCatalog` sprawdza dostępność plików bez sprawdzania ich
zawartości. Brak pliku nie uniemożliwia zapisania konfiguracji.

`ConfigurationValidator.Validate` zgłasza `parameter-unknown`,
`parameter-value` i `romset-unknown` dla nieprawidłowego wyboru.
`ValidateForStart` sprawdza również dostępność wybranego lub domyślnego
zestawu przez `IRomSetCatalog` i zgłasza `romset-missing`.
Moduły maszyn sprawdzają wybór przed zastosowaniem konfiguracji. VIC-20,
Plus/4 i PET używają także kontroli rozmiaru ROM przez sesję. Brak lub
nieprawidłowy ROM blokuje zastosowanie ustawień i zachowuje działającą maszynę.
VIC-20 stosuje wybrane bloki RAM, Plus/4 wybiera płytę i region, a PET
ogranicza wybór do obsługiwanych kombinacji modelu, RAM i firmware.
Apple I stosuje wybór monitora i RAM, a TRS-80 wybór ROM, RAM i Expansion
Interface. W TRS-80 bez interfejsu dostępne jest najwyżej 16 KB RAM.

## Ograniczenia

Raport dostępności nie potwierdza wersji ani poprawności bajtów ROM-u.
Obecne katalogi PC używają parametrów BIOS-u rodzaju `Choice` i zachowują
dotychczasowe mapowanie. Nowe zestawy wymagają definicji płyty i obsługi
wyboru przez moduł maszyny.

## Lokalne ścieżki ROM

Apple I, Kaypro, TRS-80 i SuperPET przyjmują opcjonalne ścieżki
`Emulation:Apple1MonitorRomPath`, `Apple1BasicRomPath`, `Apple1AciRomPath`,
`Apple1KrusaderRomPath`, `KayproRomPath`, `Trs80RomPath` i
`SuperPetWaterlooRomPath`. Ścieżki względne są liczone od `Emulation:RomDirectory`
(`roms` domyślnie). Gdy wskazany plik nie istnieje, moduł szuka go w swoim
standardowym katalogu. Rozmiar ROM-u jest sprawdzany podczas ładowania.

`Emulation:RomDirectory` wskazuje także katalog bazowy plików w podkatalogach
maszyn VIC-20, Plus/4, PET i powyższych rodzin. `Emulation:Apple1Firmware`
wybiera początkowy firmware Apple I, a `Emulation:Kaypro4Model` wybiera
model Kaypro 4. Wybrany później profil maszyny ma pierwszeństwo.
`Emulation:CpmDiskDirectory` zastępuje domyślny katalog dysku CP/M.
Console 6502 generuje firmware i nie wymaga pliku ROM.

## Stałe profile maszyn

Moduły bez niezależnej konfiguracji sprzętu udostępniają istniejące profile
jako wybór płyty. Adapter stosuje profil przez dotychczasową ścieżkę wyboru
przy resecie lub włączeniu. Nieobsługiwane zmiany RAM, zegara, kart i obrazów
powodują odmowę zastosowania. Gdy model udostępnia stałą wielkość RAM lub
zegar, katalog pokazuje tę wartość jako jedyną opcję. Dostępność firmware
pozostaje zależna od modułu i jego procedury ładowania.
Adaptery pokazują obecność plików systemowych używanych przez moduł, gdy
istnieje ścieżka ich ładowania. Dotyczy to także zestawów wieloplikowych
i alternatywnych nazw plików. Moduły generujące firmware lub korzystające
wyłącznie z nośników nie zgłaszają fikcyjnego zestawu ROM. Status nie jest
podawany, gdy adapter nie ma opisu plików.
Sprawdzenie obecności nie potwierdza zawartości ROM-u. Adapter zachowuje
dotychczasowe zachowanie modułu przy braku pliku, w tym tryb zastępczy, jeśli
moduł go udostępnia. ROM włożony jako nośnik nie zmienia statusu plików domyślnych.
