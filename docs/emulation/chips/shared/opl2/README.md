# OPL2

## Cel i zakres

Karta techniczna komponentu emulowanego w WpfApp4. Maszyny podano jako miejsca integracji, nie jako deklarację pełnej zgodności sprzętowej.

## Stan

🟠 Kod komponentu istnieje. Poziom pokrycia i znane braki: [checklista układów](../../checklist.md).

## Implementacja

- Kod: [AdLibOpl2.cs](../../../../../src/Emulation/WpfApp4.Emu.Music.AdLib/AdLibOpl2.cs).
- Synteza: [AdLibOpl2.Synthesis.cs](../../../../../src/Emulation/WpfApp4.Emu.Music.AdLib/AdLibOpl2.Synthesis.cs), [tablice](../../../../../src/Emulation/WpfApp4.Emu.Music.AdLib/Ym3812Tables.cs).
- Użycie: PC AdLib/Sound Blaster, odtwarzacz.


## Walidacja i referencje

Kod syntezy wywodzi się z ymfm na licencji BSD-3-Clause. [Licencja i rewizja](../../../../../src/Emulation/WpfApp4.Emu.Music.AdLib/ymfm-LICENSE.md).
[Procedura porównania](../../../../../tools/diagnostics/opl2/README.md) sprawdza każdą próbkę w natywnej częstotliwości i odczyty statusu. Jedenaście zestawów obejmujących przebiegi, sprzężenie, rytm, zmiany rejestrów, CSM i timery dało 51 338 zgodnych próbek oraz 17 zgodnych odczytów statusu. Test nie porównuje analogowego wyjścia układu ani resamplera hosta.

Pozostałe ograniczenia są opisane w [checkliście](../../checklist.md) oraz [inwentarzu](../../inventory.md). Zgodność z ymfm w tych zestawach nie potwierdza zgodności ze wszystkimi rewizjami sprzętu.

## Powiązane materiały

[Indeks układów](../../README.md), [checklista](../../checklist.md).
