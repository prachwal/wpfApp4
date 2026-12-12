# Action 53 (mapper 28) — plan implementacji

**Cel:** wielogrowy kartridż homebrew. Zasady wspólne: [00-common.md](00-common.md).

**Stan:** wykonany 2026-12-12. Aktualizacja: 2026-12-12. ROM-y lokalne: 4.

## Zachowanie (nesdev „Action 53 mapper”; wzór banków przepisać stamtąd)

- `$5000-$5FFF` wybiera rejestr (bity 7 i 0 wartości): `$00` bank CHR, `$01` bank PRG wewnętrzny, `$80` tryb, `$81` bank zewnętrzny. Zapis `$8000-$FFFF` trafia do wybranego.
- Tryb: bity 0-1 lustro (0 jeden ekran dolny, 1 górny, 2 pionowe, 3 poziome); bity 2-3 układ PRG (0/1: 32 KiB; 2: stały `$8000`; 3: stały `$C000`); bity 4-5 wielkość gry 32/64/128/256 KiB.
- W trybach jednoekranowych bit 4 zapisu do `$00`/`$01` ustawia stronę.
- Po włączeniu w `$C000-$FFFF` jest ostatni bank.
- CHR-RAM 32 KiB (4 banki po 8 KiB), także gdy nagłówek iNES 1.0 sugeruje 8 KiB.

## Zadanie 1

**Pliki:** utwórz `Mappers/Action53.cs`, `Action53MapperTests.cs`; zmień `NesMapperFactory.cs`.

- [ ] Testy:
  - `Power_On_Maps_Last_16K_At_C000`
  - `Unrom_Style_256K`: rejestr `$81`=7, tryb `$3C`, `$01`=3 → `$8000` bank 16 KiB nr 3, `$C000` nr 15.
  - `Mode_32K`, `Single_Screen_Bit4`, `Chr_Ram_Banks_Are_Separate`, `State_Round_Trips`.
- [ ] Implementacja i `case 28`.

## Zadanie 2: ROM-y

- `other/test28.nes`: ROM testowy mappera. Pokazuje wynik na ekranie i prosi o reset („DON'T PRESS RESET UNTIL ASKED”), więc odbiór przez MCP z `emulator_control` → `reset` wtedy, gdy ekran o to poprosi.
- `other/Streemerz_bundle.nes`: odbiór obrazu i startu gry.

- [ ] Po odbiorze dodaj do `MapperRomTests.cs` test `test28` z resetem po tej samej liczbie klatek i sumą ekranu końcowego.

## Zamknięcie

Lista z [00-common.md](00-common.md#zamknięcie-każdego-planu).
