# Zapis kasety CoCo i Dragon 32

## Stan
Zapis sześciobitowych poziomów DAC do PCM WAV działa przez sesję, UI i MCP. Sprawdzono CSAVE/CLOAD przez MCP z lokalnymi ROM-ami CoCo i Dragon 32. Po odczycie LIST zwrócił zapisany program. Test magistrali sprawdza poziomy pośrednie i odtworzenie nagrywania.

## Zakres
Obecny CoCoCassetteDeck odtwarza CAS i PCM WAV. CoCoBus udostępnia wejście kasety przez PIA i steruje silnikiem przez CA2. Zapis sygnału do WAV jest podłączony. Fizyczny interfejs korzysta z wyjścia DAC, które ma też inne zastosowania.

## Źródła techniczne
- [Tandy Technical Reference Manual](https://coco3.org/CoCo/Documents/TechnicalReference.pdf) opisuje tłumik DAC, silnik i format taśmy.
- [MAME coco_cas.cpp](https://github.com/mamedev/mame/blob/master/src/lib/formats/coco_cas.cpp) pokazuje rekonstrukcję przebiegu CAS.
- [XRoar](https://www.6809.org.uk/xroar/) zawiera obsługę kaset CoCo i Dragon. Porównać formaty i progi sygnału przed wyborem enkodera.

## Zadania
- [x] Prześledzić zapisy PIA2 i wyjścia DAC w CoCoBus. Sygnał kasety pochodzi z bitów 2–7, niezależnie od wyboru źródła głośnika.
- [x] Rejestrować poziomy w taktach CPU podczas pracy silnika i nagrywania. Wyłączenie silnika zatrzymuje przesuw taśmy.
- [x] Zapisać PCM WAV z nagłówkiem RIFF. Zachować WAV dla dowolnego przebiegu.
- [x] Połączyć zapis, zatrzymanie i zapis stanu z sesją oraz MCP. Zapis pliku wymaga jawnej operacji.
- [x] Testować zatrzymanie silnika, poziomy i czasy impulsów, odczyt WAV oraz odtworzenie stanu podczas nagrywania.
- [x] Przez MCP wykonać CSAVE i CLOAD w obu profilach. Porównano 12 bajtów programu w RAM przed zapisem i po odczycie. Po wyczyszczeniu ekranu RUN wyświetlił oczekiwaną wartość.

