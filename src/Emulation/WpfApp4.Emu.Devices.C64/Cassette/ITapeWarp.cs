namespace WpfApp4.Emu.Devices.Cassette;

/// <summary>
/// Przyspieszenie hosta podczas odtwarzania taśmy (tape warp): maszyna dostaje N razy więcej cykli na odcinek czasu rzeczywistego,
/// a impulsy taśmy zostają w oryginalnej skali cykli. Dzięki temu standardowy KERNAL ładuje program szybciej, czego nie potrafi
/// <see cref="ITapPlaybackSpeedControl"/> (skraca impulsy względem zegara maszyny, więc działa tylko z loaderami turbo).
/// </summary>
public interface ITapeWarp
{
    /// <summary>Mnożnik 1, 2, 4, 8 lub 16.</summary>
    int WarpMultiplier { get; set; }

    /// <summary>Warp jest włączony (mnożnik &gt; 1) i taśma właśnie jest odtwarzana przy włączonym silniku.</summary>
    bool WarpActive { get; }
}
