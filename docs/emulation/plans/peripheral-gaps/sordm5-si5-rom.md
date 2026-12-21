# Sord M5 — oprogramowanie SI-5

## Stan

Interfejs 8251 i CTC jest zaimplementowany. MAME opisuje M5 Terminal jako osobny kartridż 7168 B. Mapowanie takiego obrazu od 0x2000 działa przez zwykły slot kartridża. Pochodzenie zawartości opcjonalnego gniazda ROM na płytce SI-5 pozostaje niepotwierdzone.

## Zakres

SI-5 używa 8251 pod portami 0x60/0x61 oraz CTC. Osobny test dotyczy kartridża M5 Terminal, którego obraz jest dostępny lokalnie.

## Pliki i implementacja

Obszar zmian: SordSi5.cs; SordM5Bus.cs; Modules.SordM5.

MAME `m5.cpp` wymienia SI-5 jako 8251 i ROM wśród TODO. Lista `m5_cart.xml` podaje M5 Terminal, 7168 B, SHA-1 `53c093d4c3c5ba990bf8673963f9ff529e99a252`. Plik `M5 Terminal (19xx)(-).bin` z lokalnego archiwum `Sord_M5_2012_04_23.zip` ma ten rozmiar i sumę SHA-1. Jest to identyfikacja obrazu kartridża. Pochodzenie zawartości opcjonalnego gniazda ROM na płytce SI-5 pozostaje osobnym pytaniem. Użytkownik może zamontować własny obraz jako kartridż i włączyć SI-5. Test diagnostyczny uruchamia kartridż tej wielkości i sprawdza pętlę TX/RX przez Z80.

Skrypt `python scripts/check-sord-si5-mcp.py` sprawdza bieżący build z lokalnym BIOS-em zgodnym z SHA-1 MAME. Kartridż diagnostyczny wysyła `Z`, odbiera echo i zapisuje `5A` pod `7000h`. Test MCP przeszedł.

Polecenie `python scripts/check-sord-si5-mcp.py --terminal-rom <ścieżka-do-obrazu>` uruchamia lokalny M5 Terminal w slocie kartridża. Po wyjściu z konfiguracji sprawdzono na ekranie `M5TERMINAL` i `:Ready !`. Zapis stanu przez MCP potwierdził dla 8251 tryb `4Ah` i polecenie `37h`. Klawisz Q dał małe `q` w wyjściu `serial_read`. Znak `K` wysłany przez `serial_send` pojawił się na ekranie. Pętla zwrotna wysłała i wyświetliła `z`.

Kartridż konfiguruje CTC0 pod portem `00h` i zapisuje adres procedury odbioru `2A64h` pod `7000h`. Schemat płyty głównej prowadzi EXINT na wejście CK0 (pin 23 układu IC19). Wejście CK1 jest zwarte do masy, a monitor używa wektora CTC1 dla timera muzyki. W modelu skorygowano więc połączenie odwróconego RxRDY, które wcześniej wskazywało CTC1. [Schemat płyty głównej M5](https://www.8bity.cz/files/Sord/sord_m5_scheme_mono.bmp), [tablica wektorów monitora](https://www.8bity.cz/files/Sord/Sord_Monitor_ROM-komentovany_vypis.pdf#page=118)

Model 8251 rozdziela rejestr nadawczy i rejestr przesuwny. Test sprawdza kolejkę dwóch znaków oraz odtworzenie podczas transmisji. [Dokumentacja Intel 8251A](https://datasheet.octopart.com/P8251A-Intel-datasheet-37652287.pdf#page=15) opisuje osobne znaczenie bitów TxRDY i TxEMPTY. [Schemat zgodnej karty SORDm5F](https://hardyboy.livedoor.blog/archives/10225772.html) potwierdza użycie 8251A i połączenie RxRDY z przerwaniem zewnętrznym.

- [x] Sprawdzić schemat SI-5 i dekodowanie wyboru ROM-u. Oryginalny zrzut pozostaje do pozyskania.
- [x] Schemat SI-5 pokazuje ROM 2364/2764 i wybór CE zworą. Dodano wariant ROM1 pod 2000h–3FFFh, lokalny `si5.rom`, ochronę przed konfliktem kartridża i zapis ROM-u w stanie maszyny.
- [x] Testy sprawdzają granice mapy, konflikt, zapis i odtworzenie stanu. Diagnostyczny ROM wykonuje pętlę TX/RX przez MCP.
- [x] Odwzorować drugie położenie I2 na podstawie połączenia B23 (EXM). Model udostępnia 4 KiB pod 6000h–6FFFh. Testy sprawdzają granice, konflikt kartridża i odtworzenie stanu. Interpretacja połączenia wymaga jeszcze potwierdzenia na fizycznej karcie.
- [x] Zidentyfikować lokalny kartridż M5 Terminal według rozmiaru i SHA-1 z katalogu MAME.
- [x] Uruchomić kartridż M5 Terminal i potwierdzić TX oraz stan 8251 przez MCP.
- [x] Potwierdzić ścieżkę przerwania RX i odbiór znaku przez M5 Terminal. Test regresji sprawdza priorytet CTC0 przy oczekującym CTC1 i pobranie wektora przed potwierdzeniem przerwania.
- [ ] Pozyskać potwierdzony zrzut opcjonalnego ROM-u z płytki SI-5 i zweryfikować jego działanie.

## Odbiór

- [x] Dodatkowy test obejmuje skasowanie przepełnienia odbiornika i reset wewnętrzny 8251, po którym można ponownie wybrać tryb nadawania.
- [x] Uruchomienie terminala z lokalnego ROM-u; pętla zwrotna TX/RX i stan rozszerzenia przez MCP.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Schemat SI-5](https://dlabi.cz/data/imgs/schemata/PCB-schema-M5-SIO.png) pokazuje 8251, opcjonalny ROM 8 KB i połączenie sygnału przerwania. Wybór źródła CE zależy od połączenia zwory. Zawartość ROM-u i konfiguracja oryginalnej karty pozostają niepotwierdzone.
- [Mapa sygnałów GA015](https://hardyboy.livedoor.blog/archives/cat_242269.html) opisuje EXM dla 6000h–6FFFh. Wybór EXM udostępniono w MCP jako `si-5-exm`. Diagnostykę można uruchomić przez `python scripts/check-sord-si5-mcp.py --board-rom --external-memory`.
- [Lista kartridży MAME](https://github.com/mamedev/mame/blob/master/hash/m5_cart.xml)
- [Opis współczesnej karty z terminalem](https://hardyboy.livedoor.blog/archives/cat_242269.html)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)

