# Sord M5 — oprogramowanie SI-5

## Stan

Interfejs 8251 i CTC jest zaimplementowany. MAME opisuje M5 Terminal jako osobny kartridż 7168 B. Mapowanie takiego obrazu od 0x2000 działa przez zwykły slot kartridża. Schemat oryginalnego SI-5 i obecność terminala w tej karcie pozostają niepotwierdzone.

## Zakres

SI-5 używa 8251, porty 0x60/0x61 i CTC. ROM terminala pozostaje niepotwierdzony.

## Pliki i implementacja

Obszar zmian: SordSi5.cs; SordM5Bus.cs; Modules.SordM5.

MAME `m5.cpp` wymienia SI-5 jako 8251 i ROM wśród TODO. Lista `m5_cart.xml` podaje M5 Terminal, 7168 B, SHA-1 `53c093d4c3c5ba990bf8673963f9ff529e99a252`. Użytkownik może zamontować własny obraz jako kartridż i włączyć SI-5. Test diagnostyczny uruchamia kartridż tej wielkości i sprawdza pętlę TX/RX przez Z80.

Skrypt `python scripts/check-sord-si5-mcp.py` sprawdza bieżący build z lokalnym BIOS-em zgodnym z SHA-1 MAME. Kartridż diagnostyczny wysyła `Z`, odbiera echo i zapisuje `5A` pod `7000h`. Test MCP przeszedł. Oryginalny terminal i dekoder ROM-u SI-5 nadal wymagają weryfikacji.

Model 8251 rozdziela rejestr nadawczy i rejestr przesuwny. Test sprawdza kolejkę dwóch znaków oraz odtworzenie podczas transmisji. [Dokumentacja Intel 8251A](https://datasheet.octopart.com/P8251A-Intel-datasheet-37652287.pdf#page=15) opisuje osobne znaczenie bitów TxRDY i TxEMPTY. [Schemat zgodnej karty SORDm5F](https://hardyboy.livedoor.blog/archives/10225772.html) potwierdza użycie 8251A i połączenie RxRDY z przerwaniem zewnętrznym.

- [x] Sprawdzić schemat SI-5 i dekodowanie wyboru ROM-u. Oryginalny zrzut pozostaje do pozyskania.
- [x] Schemat SI-5 pokazuje ROM 2364/2764 i wybór CE zworą. Dodano wariant ROM1 pod 2000h–3FFFh, lokalny `si5.rom`, ochronę przed konfliktem kartridża i zapis ROM-u w stanie maszyny.
- [x] Testy sprawdzają granice mapy, konflikt, zapis i odtworzenie stanu. Diagnostyczny ROM wykonuje pętlę TX/RX przez MCP.
- [x] Odwzorować drugie położenie I2 na podstawie połączenia B23 (EXM). Model udostępnia 4 KiB pod 6000h–6FFFh. Testy sprawdzają granice, konflikt kartridża i odtworzenie stanu. Interpretacja połączenia wymaga jeszcze potwierdzenia na fizycznej karcie.
- [ ] Uruchomić oryginalny terminal z potwierdzonym zrzutem SI-5.

## Odbiór

- [ ] Uruchomienie terminala z lokalnego ROM-u; pętla zwrotna TX/RX i stan rozszerzenia przez MCP.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Schemat SI-5](https://dlabi.cz/data/imgs/schemata/PCB-schema-M5-SIO.png) pokazuje 8251, opcjonalny ROM 8 KB i połączenie sygnału przerwania. Wybór źródła CE zależy od połączenia zwory. Zawartość ROM-u i konfiguracja oryginalnej karty pozostają niepotwierdzone.
- [Mapa sygnałów GA015](https://hardyboy.livedoor.blog/archives/cat_242269.html) opisuje EXM dla 6000h–6FFFh. Wybór EXM udostępniono w MCP jako `si-5-exm`. Diagnostykę można uruchomić przez `python scripts/check-sord-si5-mcp.py --board-rom --external-memory`.
- [Lista kartridży MAME](https://github.com/mamedev/mame/blob/master/hash/m5_cart.xml)
- [Opis współczesnej karty z terminalem](https://hardyboy.livedoor.blog/archives/cat_242269.html)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)

