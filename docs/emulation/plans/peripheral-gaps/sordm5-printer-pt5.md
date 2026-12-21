# Sord M5 — drukarka PT-5

## Stan

Instrukcja BASIC-F wymienia PT-5 obok innych drukarek Centronics. Test Z80 sprawdza oczekiwanie na BUSY i przekazanie bajtów, również z ustawionym najstarszym bitem. Stan magistrali zachowuje zatrzaśnięty bajt i BUSY przy odtwarzaniu. Profil Sord PT-5 udostępnia podgląd tekstu i kolumn ESC K z BASIC-F.

## Zakres

PT-5 to drukarka termiczna. Podgląd interpretuje strumień BASIC-F, zachowując istniejący odbiornik Centronics. Fizyczny mechanizm, czas BUSY, brak papieru i przewijanie pozostają niezweryfikowane.

## Pliki i implementacja

Obszar zmian: SordM5Bus.cs; wspólne Devices.Printers.

Schemat płyty M5 prowadzi PBUSY z P12 przez inwerter IC46 (74LS240) do D1. Podciąganie przez RN4 daje READY=0 przy odłączonej drukarce. `SordM5Bus` zwraca READY na bicie 1 portu `50h` i przekazuje bajt z `40h` po zboczu strobe (bit 0 portu `50h`). Podłączony odbiornik bajtów zgłasza READY również po resecie i odtworzeniu stanu. [Schemat płyty Sord M5](https://www.8bity.cz/files/Sord/sord_m5_scheme_mono.bmp)

W etapie 5 zgłoszenia #48 potwierdzono polecenia porównawcze w §2.06 instrukcji BASIC-F. `LIST "PRT:"` pomija inwersyjne znaki sterujące w listingu. `LIST "PRI:"` zachowuje je w wydruku na PT-5 lub innej drukarce z wyjściem graficznym. Ta para poleceń na tym samym listingu daje próbkę do porównania bajtów portu `40h`, strobe i BUSY portu `50h` oraz wydruku. [Instrukcja BASIC-F, §2.06](https://www.8bity.cz/files/Sord/Sord_Basic-F_CZ.pdf#page=15)

Odbiór pozostaje częściowy. Podgląd przyjmuje konwencję ESC K z [instrukcji Epson FX-80](https://files.support.epson.com/pdf/fx80__/fx80__uv.pdf#page=168), z najstarszym bitem u góry i odstępami 1/60″ poziomo oraz 1/72″ pionowo. Są to założenia interpretacji strumienia, potwierdzonego śladem BASIC-F, wymagające porównania z wydrukiem PT-5. Litery używają wspólnych przybliżonych glifów. Brakuje instrukcji mechanizmu PT-5 lub śladu z fizycznej drukarki i odpowiadającego mu wydruku. Przebieg BUSY i reakcja na reset lub brak papieru wymagają pomiaru.

W próbie MCP tymczasowa instancja Sord M5 przyjęła kartridż BASIC-F (SHA-1 `9942b8f05a441b5dee7ab31ec5b8a643f7e268b8`) i przez panel drukarki dołączyła odbiornik bajtów Epson FX-80. Polecenia wpisano przez `keyboard_send`, przytrzymując oddzielnie Shift dla cudzysłowu. Po poprawce READY akcja `printer_raw` zwróciła 12 bajtów dla `PRT:` i 122 bajty dla `PRI:`, identyczne z danymi z próby rdzenia opisanej poniżej.

W osobnym teście rdzenia uruchomiono oryginalny BIOS i BASIC-F. Przy zerowym bicie 1 portu `50h` komenda `LIST "PRT:"` pozostała w pętli `179Ch–17A1h`. Procedura `POTCH` czeka na wysoki bit 1 (READY), przesyła bajt przez `40h` i zmienia bit strobe portu `50h`. Po wymuszeniu READY w próbie listing `10 REM PT5` dał następujące dane na zboczu strobe:

- `LIST "PRT:"` — `31 30 20 72 65 6D 20 70 74 35 0D 0A` (tekst i CR LF).
- `LIST "PRI:"` — 122 bajty. Dziesięć bloków `1B 4B 08 00` i po osiem bajtów rastra w każdym, następnie CR LF. Pierwszy blok rastra to `00 00 42 FE 02 00 00 00`.

Próba ustala, jakie dane wysyła BIOS przy gotowym odbiorniku. Przyjęcie rastra przez PT-5 oraz przebieg BUSY wymagają pomiaru sprzętu. [Komentowany listing Sord M5 MONITOR ROM, procedura POTCH](https://www.8bity.cz/files/Sord/Sord_Monitor_ROM-komentovany_vypis.pdf#page=66)

- [x] Instrukcja BASIC-F potwierdza połączenie PT-5 przez Centronics. PI-5 służy do podłączenia FD-5.
- [ ] Ustalić komendy i status mechanizmu z instrukcji PT-5.
- [x] Dodać podgląd strumienia BASIC-F w istniejącym odbiorniku Centronics i testy kolumn, długości oraz urwanego polecenia.
- [ ] Odtworzyć znaną sekwencję tekstu i grafiki z instrukcji, sprawdzić BUSY i reset.

## Odbiór

- [x] `python scripts/check-sord-pt5-mcp.py --basic <lokalny-kartridż>` porównuje 12 bajtów tekstu i 122 bajty grafiki. Dla listingu `10 REM PT5` tekst kończy się CR LF, a grafika zawiera dziesięć bloków `1B 4B 08 00` i CR LF. Skrypt wybiera profil podglądu PT-5 i zapisuje PNG przez MCP.
- [ ] Próbki tekstu i grafiki z oryginalnego programu; sprawdzenie BUSY i resetu.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)
- [Instrukcja BASIC-F, opis drukarki](https://www.8bity.cz/files/Sord/Sord_Basic-F_CZ.pdf#page=12)

