# IBM PS/2 Model 50 i 60: gniazda MCA bez kart (T15.21)

Płyty `ibm-ps2-50` (4 gniazda) i `ibm-ps2-60` (8 gniazd) mają w katalogu (`PcBoards`) gniazda `SlotBus.Mca`. W katalogu kart (`PcCards`, `PcCatalogs.Ps2`) nie ma żadnej karty Micro Channel, więc **gniazda MCA są puste i nic się do nich nie wkłada**. Działają tylko elementy planarne (płyta): `planar-vga`, `planar-fdc-144`, `planar-hdc-at`, `planar-serial`, `planar-parallel` oraz koprocesor.

Co z tego wynika:

- Karty ISA (AdLib, Sound Blaster, NE2000, EGA, CGA itd.) nie pasują do magistrali MCA: `CompatibleWith` ich nie oferuje na tych płytach, a ręczne umieszczenie w gnieździe walidator odrzuca (`board-mismatch`); `machine_configure place` powinno zwrócić ten błąd (walidator jest ten sam; nie sprawdzone przez MCP). Test: `PcCatalogTests.CompatibleWith_MatchesWpfAppExclusionTable` i `PcPs2BoardTests.McaBoards_OfferNoIsaCards_OnlyThePlanarParts`.
- Maszyna 50 albo 60 nie ma dźwięku ani sieci. Karty ISA daje tylko płyta `ibm-ps2-30-286` (3 gniazda ISA 16-bit; AdLib, Sound Blaster, NE2000).
- Nie ma konfiguracji kart Micro Channel: porty wyboru gniazda 94h/96h, rejestry POS (100h-107h), pliki opisu adaptera (ADF), identyfikatory kart, arbitraż magistrali ani 32-bitowy transfer. BIOS AT 5170, na którym te płyty startują, i tak nie zna POS ani bajtu modelu, więc brak tych portów niczego nie psuje (BIOS PS/2 IBM nie jest dostępny lokalnie).
- Liczba i etykiety gniazd (4 i 8) są w katalogu dla wiernego opisu płyty i dla przyszłych kart, ale dziś nie mają żadnego skutku w emulacji.

Dodanie karty MCA wymagałoby nowych wpisów w `PcCards` (z magistralą `Mca`), POS i identyfikatorów kart w `AtBus` oraz BIOS-u PS/2 do ich konfiguracji. Nie jest to planowane w T15.
