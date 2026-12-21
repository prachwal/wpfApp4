# Sord M5 — zapis kasety

## Stan

Wdrożono rejestrację MIC, eksport WAV i montowanie PCM WAV. Test diagnostyczny Z80 odzyskuje z nagrania program i go wykonuje. Próbkowanie w teście jest taktowane przez harness. Test magistrali sprawdza zatrzymanie silnika oraz odtworzenie stanu. MCP potwierdziło zapis WAV z kartridża diagnostycznego, montowanie, odtwarzanie, zatrzymanie i przewinięcie. Odbiór z oryginalnym programem pozostaje do wykonania.

## Zakres

Test `SordIplTapeTests` potwierdza odczyt i wykonanie wygenerowanego CAS przez lokalny MONITOR ROM. Każdy bit ma jeden okres odpowiedniej częstotliwości, zgodnie z MAME. Test wymaga lokalnego `bios.rom`.

Test `MonitorRecordsTapeThatAnotherMonitorLoads` zapisuje nagłówek i dane procedurami MONITOR-a, eksportuje WAV i wykonuje program w drugim Sord M5. Program zapisujący wyłącza przerwania na czas transmisji. Polaryzacja MIC odpowiada `m5.cpp` w MAME.

Port 0x50 bit 0 wyjście MIC, bit 1 steruje silnikiem. Rejestrować zbocza według zegara Z80, zachować przerwy i pilot.

## Pliki i implementacja

Obszar zmian: SordM5CassetteDeck.cs; SordM5Bus.cs.

`SordM5CassetteDeck.Load` dekoduje bloki H/D/E/F, `Advance` przełącza `Level`. MAME `sordm5_tap_load` w `src/lib/formats/sord_cas.cpp` generuje 1575/3150 Hz i bity startowe 1,0 przed 8 bitami danych. Format CAS nie ma procedury zapisu.

- [x] W `SordM5Bus.Out` przechwycić MIC z bitu 0 portu 0x50 oraz stan silnika z bitu 1. Przekazywać czas zbocza do nowego rejestratora WAV PCM.
- [x] W `SordM5CassetteDeck` zachować bufor, poziom i czas ostatniego zbocza w `SordM5TapeState`. Ustalić zachowanie przy nagrywaniu na istniejącej taśmie.
- [x] Testować impulsy 1575/3150 Hz, pauzy silnika i restore. Nagranie programu odczytać ponownie przez CPU.

## Odbiór

- [x] Zapis przez lokalny MONITOR, eksport WAV i ponowny odczyt oraz wykonanie przez MONITOR.

- [x] Odczyt CAS i wykonanie programu przez lokalny MONITOR ROM; odtworzenie licznika CTC bez SI-5.

- [x] Nagranie diagnostyczne → ponowny odczyt przez CPU; zatrzymanie i przewinięcie; MCP zapis i ponowne montowanie.

Nagrywanie tworzy osobny bufor. Zamontowany plik pozostaje bez zmian, a zapis WAV wymaga nowej ścieżki. Przywrócenie stanu bez taśmy opróżnia napęd.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Dekoder CAS MAME](https://github.com/mamedev/mame/blob/master/src/lib/formats/sord_cas.cpp)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)

