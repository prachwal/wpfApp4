# Układy i podzespoły emulowane

## Cel i zakres

Indeks dokumentacji technicznej układów, kontrolerów i procesorów emulowanych w WpfApp4. Każdy komponent ma własny katalog i `README.md`, który prowadzi do kodu, testów, znanych ograniczeń i wybranych źródeł porównawczych.

## Stan

Obowiązuje. Statusy checklisty odzwierciedlają kod i testy w repozytorium na 2026-12-11; nie oznaczają zgodności z każdym wariantem sprzętowym.

## Indeksy

- [Pełny inwentarz i relacje między maszynami](inventory.md) — przeniesiony dotychczasowy spis układów.
- [Lista pokrycia i luki](checklist.md) — zielone, pomarańczowe i czerwone statusy wraz z dowodami.
- [Układy Amigi 500](amiga-500/README.md) — przeniesiony dotychczasowy audyt OCS.

## Współdzielone układy

| Układ | Dokument |
|---|---|
| VIA 6522 | [via-6522](shared/via-6522/README.md) |
| PIA 6820/6821 | [pia-6820](shared/pia-6820/README.md) |
| PPI 8255 | [ppi-8255](shared/ppi-8255/README.md) |
| CRTC 6845/6545 | [crtc-6845](shared/crtc-6845/README.md) |
| WD1793 | [wd1793](shared/wd1793/README.md) |
| µPD765 | [upd765](shared/upd765/README.md) |
| AY-3-8910/YM2149 | [ay-3-8910](shared/ay-3-8910/README.md) |
| SID 6581 | [sid-6581](shared/sid-6581/README.md) |
| VIC-II | [vic-ii](shared/vic-ii/README.md) |
| CIA 6526/8520 | [cia-6526](shared/cia-6526/README.md) |
| MFP 68901 | [mfp-68901](shared/mfp-68901/README.md) |
| SCC 8530 | [scc-8530](shared/scc-8530/README.md) |
| ACIA 6551 | [acia-6551](shared/acia-6551/README.md) |
| UART kabla szeregowego | [serial-line-uart](shared/serial-line-uart/README.md) |
| Paula audio | [paula-audio](shared/paula-audio/README.md) |
| Paula UART | [paula-uart](shared/paula-uart/README.md) |
| Denise | [denise](shared/denise/README.md) |
| POKEY | [pokey](shared/pokey/README.md) |
| OPL2 | [opl2](shared/opl2/README.md) |

## Układy maszyn

| Rodzina | Dokumentacja |
|---|---|
| Amiga 500 | [indeks układów](amiga-500/README.md) |
| Atari 800 i Atari ST | [Atari](machines/atari/README.md) |
| Macintosh Classic | [Macintosh](machines/macintosh/README.md) |
| PC/XT/AT | [PC](machines/pc/README.md) |
| Apple Lisa | [Apple Lisa](machines/apple-lisa/README.md) |
| Sharp X68000 | [X68000](machines/x68000/README.md) |
| Pozostałe maszyny | [indeks układów według maszyn](machines/README.md) |

## Procesory

Rdzenie CPU i koprocesory: [indeks procesorów](processors/README.md); implementacje i dowody pokrycia znajdują się w [checkliście](checklist.md#procesory).

## Źródło prawdy

Kod i testy są źródłem prawdy o stanie implementacji. Dokumenty maszynowe pozostają nadrzędne dla integracji całego komputera. Zewnętrzne referencje w kartach układów służą do porównania zachowania; same w sobie nie dowodzą zgodności.
