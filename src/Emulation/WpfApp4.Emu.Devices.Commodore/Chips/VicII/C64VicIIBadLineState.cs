namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Niemutowalny stan sekwencera Bad Line i display dla jednego cyklu rastra.</summary>
/// <param name="RasterLine">Linia rastra, której dotyczy stan.</param>
/// <param name="RasterCycle">Cykl w linii, 1-based, na początku którego próbkowano warunek.</param>
/// <param name="SampledBadLineCondition">Bad Line Condition próbkowana na początku tego cyklu.</param>
/// <param name="DenLatched">Czy DEN został zatrzaskiwany w linii <c>$30</c>; wymagany do odtworzenia predykatu.</param>
/// <param name="DisplayState">Czy sekwencer grafiki jest w display state (odrębny od warunku).</param>
/// <param name="MatrixDmaActive">Czy trwa sekwencja c-access rozpoczęta w próbce cyklu 14.</param>
/// <param name="CAccessFirstCycle">Pierwszy cykl bieżącej linii, w którym odbywa się c-access.</param>
/// <param name="VideoCounter">Bieżący 10-bitowy licznik VC.</param>
/// <param name="VideoCounterBase">Bieżąca 10-bitowa baza VCBASE.</param>
/// <param name="RasterCharacterCounter">3-bitowy licznik wiersza znakowego RC.</param>
/// <param name="VideoMatrixLineIndex">Liczba zakończonych c-access w tej linii (VMLI).</param>
/// <param name="ValidMatrixColumns">Liczba ważnych kolumn w buforze linii, czyli VMLI.</param>
/// <param name="BaHigh">Bieżący poziom BA.</param>
/// <param name="PreviousBaHigh">Poziom BA w poprzednim cyklu.</param>
/// <param name="AecHigh">Bieżące posiadanie phi2: high oznacza CPU, low mastera VIC.</param>
/// <param name="PreviousAecHigh">Posiadanie phi2 w poprzednim cyklu.</param>
/// <remarks>
/// Typ rozdziela wartości, które wcześniej były jednym polem: próbkowany warunek, display state
/// i faktycznie trwające DMA to trzy odrębne fakty. Snapshot jest niemutowalny, więc nadaje się
/// do replayu od dowolnego cyklu.
/// </remarks>
public sealed record C64VicIIBadLineState(
    int RasterLine,
    int RasterCycle,
    bool SampledBadLineCondition,
    bool DenLatched,
    bool DisplayState,
    bool MatrixDmaActive,
    int CAccessFirstCycle,
    ushort VideoCounter,
    ushort VideoCounterBase,
    byte RasterCharacterCounter,
    int VideoMatrixLineIndex,
    int ValidMatrixColumns,
    bool BaHigh,
    bool PreviousBaHigh,
    bool AecHigh,
    bool PreviousAecHigh);
