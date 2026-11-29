namespace WpfApp4.Emu.Abstractions;

/// <summary>The two modifier keys of an 8-bit Commodore besides SHIFT. The values are their codes in the KERNAL key tables.</summary>
public enum CbmModifier : byte
{
    None = 0,
    Commodore = 0x02,
    Control = 0x04,
}

/// <summary>A Commodore keyboard whose CTRL and C= keys can be pressed with another key, or held on their own.</summary>
public interface ICbmModifierKeys
{
    /// <summary>Queues a key pressed together with the modifier. False when the queue is full.</summary>
    bool TryEnqueueChord(CbmModifier modifier, byte value);

    /// <summary>Holds or releases the modifier key in the matrix, as a finger would.</summary>
    void SetModifier(CbmModifier modifier, bool held);
}
