namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Określa odczyt i zapis bajtów pod 16-bitowymi adresami pamięci.</summary>
public interface IMemoryBus
{
    /// <summary>Odczytuje bajt z podanego adresu.</summary>
    /// <param name="address">Adres z zakresu od <c>0x0000</c> do <c>0xFFFF</c>.</param>
    /// <returns>Bajt widoczny pod wskazanym adresem dla danego typu magistrali.</returns>
    byte Read(ushort address);

    /// <summary>Zapisuje bajt pod podanym adresem.</summary>
    /// <param name="address">Adres z zakresu od <c>0x0000</c> do <c>0xFFFF</c>.</param>
    /// <param name="value">Wartość bajtu do zapisania.</param>
    void Write(ushort address, byte value);
}
