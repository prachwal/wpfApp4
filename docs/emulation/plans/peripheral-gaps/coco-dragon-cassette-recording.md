# Zapis kasety CoCo i Dragon 32

## Stan
Częściowo wdrożone. Zapis poziomów DAC do PCM WAV działa przez sesję, UI i MCP. Sprawdzono CSAVE/CLOAD przez MCP z lokalnymi ROM-ami CoCo i Dragon 32. Po odczycie LIST zwrócił zapisany program.

## Zakres
Obecny CoCoCassetteDeck odtwarza CAS i PCM WAV. CoCoBus udostępnia wejście kasety przez PIA i steruje silnikiem przez CA2. Zapis sygnału do WAV jest podłączony. Fizyczny interfejs korzysta z wyjścia DAC, które ma też inne zastosowania.

## Źródła techniczne
- [Tandy Technical Reference Manual](https://coco3.org/CoCo/Documents/TechnicalReference.pdf) opisuje tłumik DAC, silnik i format taśmy.
- [MAME coco_cas.cpp](https://github.com/mamedev/mame/blob/master/src/lib/formats/coco_cas.cpp) pokazuje rekonstrukcję przebiegu CAS.
- [XRoar](https://www.6809.org.uk/xroar/) zawiera obsługę kaset CoCo i Dragon. Porównać formaty i progi sygnału przed wyborem enkodera.

## Zadania
- [ ] Prześledzić zapisy PIA2 i wyjścia DAC w CoCoBus. Ustalić maskę i zależności od multipleksera dla obu profili.
- [ ] Dodać rejestrację poziomów z czasem w taktach CPU, aktywną po włączeniu silnika i wyborze nagrywania w UI. Zachować przerwy i nie rejestrować dźwięku niezwiązanego z taśmą.
- [ ] Zapisać PCM WAV z poprawnym nagłówkiem RIFF. CAS dodać tylko po rozpoznaniu poprawnych bloków i sum kontrolnych. Przy nieznanym przebiegu zachować WAV.
- [ ] Połączyć zapis, zatrzymanie i zapis stanu z CoCoEmulatorSession oraz kontraktami nośników i MCP. Nie nadpisywać zamontowanego pliku bez jawnej operacji zapisu.
- [ ] Testować zatrzymanie silnika, poziomy i czasy impulsów, odczyt nagranego WAV oraz odtworzenie stanu podczas nagrywania.
- [ ] Przez MCP wykonać CSAVE i CLOAD w obu profilach. Porównać program w RAM i ponownie uruchomić go z zapisanego pliku.

