namespace WpfApp4.Emu.Abstractions;

/// <summary>Wejście pióra świetlnego maszyny: dotknięcie piksela widocznego obrazu i przycisk pióra.</summary>
public interface ILightPenInput
{
    /// <summary>Zatrzaskuje pozycję pióra na pikselu obrazu maszyny; false, gdy piksel jest poza obrazem albo zatrzask jest już zajęty.</summary>
    bool TriggerLightPenAtVisiblePixel(int x, int y);

    void SetLightPenButton(bool pressed);
}
