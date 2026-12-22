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

## Zestawy ROM

Zestaw zawiera identyfikator, etykietę i role plików. Każda rola ma listę
alternatywnych ścieżek względem katalogu ROM. Wystarczy jeden istniejący plik
dla każdej roli. `RomSetCatalog` sprawdza dostępność plików bez sprawdzania ich
zawartości. Brak pliku nie uniemożliwia zapisania konfiguracji.

`ConfigurationValidator.Validate` zgłasza `parameter-unknown`,
`parameter-value` i `romset-unknown` dla nieprawidłowego wyboru.
`ValidateForStart` sprawdza również dostępność wybranego lub domyślnego
zestawu przez `IRomSetCatalog` i zgłasza `romset-missing`.
Wywołanie tej metody przez moduły maszyn pozostaje osobnym etapem integracji.

## Ograniczenia

Raport dostępności nie potwierdza wersji ani poprawności bajtów ROM-u.
Obecne katalogi PC używają parametrów BIOS-u rodzaju `Choice` i zachowują
dotychczasowe mapowanie. Nowe zestawy wymagają definicji płyty i obsługi
wyboru przez moduł maszyny.
