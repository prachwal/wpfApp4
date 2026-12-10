using System.IO;

namespace WpfApp4.Emu.Machines.C64.Cartridges;

/// <summary>Kartridż w porcie rozszerzeń C64. Wołany pod blokadą magistrali (wątek emulacji); właściwości wolno czytać z UI.</summary>
public interface IC64Cartridge
{
    string Name { get; }
    int HardwareType { get; }
    int SizeKb { get; }
    /// <summary>true = linia /GAME niska.</summary>
    bool Game { get; }
    /// <summary>true = linia /EXROM niska.</summary>
    bool Exrom { get; }
    /// <summary>true, gdy LED kartridża jest włączony.</summary>
    bool Led => false;
    /// <summary>true, gdy kartridż trzyma linię NMI aktywną.</summary>
    bool Nmi => false;
    /// <summary>true, gdy kartridż trzyma linię IRQ aktywną.</summary>
    bool Irq => false;

    byte ReadRoml(ushort offset);   // $8000-$9FFF
    byte ReadRomh(ushort offset);   // $A000-$BFFF (16K) albo $E000-$FFFF (Ultimax)
    void WriteRoml(ushort offset, byte value) { }
    void WriteRomh(ushort offset, byte value) { }
    byte ReadIo1(byte offset) => 0xFF;
    void WriteIo1(byte offset, byte value) { }
    byte ReadIo2(byte offset) => 0xFF;
    void WriteIo2(byte offset, byte value) { }
    void Freeze() { }
    void Advance(long cycles) { }
    /// <summary>Powiadamia kartridż o zapisie CPU do RAM pod adresem $FF00.</summary>
    void WriteFf00(byte value) { }
    /// <summary>Zwraca liczbę cykli DMA zgromadzoną od ostatniego odczytu.</summary>
    int TakeDmaCycles() => 0;
    void Reset();
}

/// <summary>Gniazdo kartridża maszyny (implementuje <see cref="Cycle.C64CycleBus"/>).</summary>
public interface IC64ExpansionPort
{
    IC64Cartridge? Cartridge { get; }
    /// <summary>Wkłada kartridż i wywołuje impuls /RESET.</summary>
    void Insert(IC64Cartridge cartridge);
    /// <summary>Wyjmuje kartridż i wywołuje impuls /RESET.</summary>
    void Eject();
    void PressReset();
    void PressFreeze() => Cartridge?.Freeze();
}

internal abstract class RomCartridge(CrtImage image, byte[][] roml, byte[][] romh) : IC64Cartridge
{
    protected int Bank;
    protected byte[][] Roml => roml;
    public string Name => image.Name;
    public int HardwareType => image.HardwareType;
    public int SizeKb => image.Chips.Sum(static chip => chip.Data.Length) / 1024;
    public bool Game { get; protected set; }
    public bool Exrom { get; protected set; }
    public virtual bool Led => false;
    public bool Nmi { get; protected set; }
    public virtual byte ReadRoml(ushort offset) => roml[Bank % roml.Length][offset];
    public virtual byte ReadRomh(ushort offset) => romh[Bank % romh.Length][offset];
    public virtual void WriteRoml(ushort offset, byte value) { }
    public virtual void WriteRomh(ushort offset, byte value) { }
    public virtual byte ReadIo1(byte offset) => 0xFF;
    public virtual void WriteIo1(byte offset, byte value) { }
    public virtual byte ReadIo2(byte offset) => 0xFF;
    public virtual void WriteIo2(byte offset, byte value) { }
    public virtual void Freeze() { }
    public virtual void Advance(long cycles) { }
    public virtual void Reset() { Bank = 0; Game = image.Game; Exrom = image.Exrom; }
}

internal sealed class NormalCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh);

/// <summary>Simons' BASIC: odczyt IO1 przełącza na 8K, zapis IO1 na 16K.</summary>
internal sealed class SimonsBasicCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override byte ReadIo1(byte offset) { Game = false; return 0xFF; }
    public override void WriteIo1(byte offset, byte value) => Game = true;
}

/// <summary>Ocean typ 1: zapis IO1 wybiera bank (bity 0-5); ROMH pokazuje ten sam bank co ROML.</summary>
internal sealed class OceanCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override void WriteIo1(byte offset, byte value) => Bank = value & 0x3F;
    public override byte ReadRomh(ushort offset) => ReadRoml(offset); // ponytail: wg pamięci z VICE ocean.c; zweryfikować na grze 256 KB, jeśli ROMH pokaże śmieci
}

/// <summary>Epyx FastLoad: odczyt ROML/IO1 ładuje kondensator; po ~512 cyklach bez niego ROML znika. IO2 to zawsze $1F00-$1FFF ROM.</summary>
internal sealed class EpyxFastLoadCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    private const int DischargeCycles = 512; // ponytail: stała z VICE; kalibrować, jeśli konkretny zrzut się wiesza
    private long _cyclesLeft;

    public override byte ReadRoml(ushort offset) { Charge(); return base.ReadRoml(offset); }
    public override byte ReadIo1(byte offset) { Charge(); return 0xFF; }
    public override byte ReadIo2(byte offset) => Roml[0][0x1F00 + offset];
    public override void Advance(long cycles)
    {
        if (_cyclesLeft <= 0) return;
        _cyclesLeft -= cycles;
        if (_cyclesLeft <= 0) Exrom = false;
    }
    public override void Reset() { base.Reset(); Charge(); }
    private void Charge() { _cyclesLeft = DischargeCycles; Exrom = true; }
}

/// <summary>Magic Desk / Domark / HES Australia: zapis IO1 — bity 0-6 bank, bit 7 wyłącza kartridż.</summary>
internal sealed class MagicDeskCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override void WriteIo1(byte offset, byte value) { Bank = value & 0x7F; Exrom = (value & 0x80) == 0; }
}

/// <summary>Action Replay 4.2/5/6: IO1 controls the ROM bank, PLA lines and 8 KB RAM window.</summary>
internal sealed class ActionReplayCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    private readonly byte[] _ram = new byte[0x2000];
    private byte _register;
    private bool _ramEnabled;
    private bool _active = true;

    public override byte ReadRoml(ushort offset) => _ramEnabled ? _ram[offset] : base.ReadRoml(offset);
    public override byte ReadRomh(ushort offset) => base.ReadRoml(offset);

    public override void WriteRoml(ushort offset, byte value)
    {
        if (_ramEnabled) _ram[offset] = value;
    }

    public override byte ReadIo1(byte offset) => _active ? _register : (byte)0xFF;

    public override void WriteIo1(byte offset, byte value)
    {
        if (!_active) return;
        _register = value;
        Bank = (value >> 3) & 3;
        _ramEnabled = (value & 0x20) != 0;
        if ((value & 0x40) != 0) Nmi = false;
        Game = (value & 1) != 0;
        Exrom = (value & 2) == 0;
        if ((value & 4) != 0) _active = false;
    }

    public override byte ReadIo2(byte offset) => !_active ? (byte)0xFF : _ramEnabled ? _ram[0x1F00 + offset] : base.ReadRoml((ushort)(0x1F00 + offset));

    public override void WriteIo2(byte offset, byte value)
    {
        if (_active && _ramEnabled) _ram[0x1F00 + offset] = value;
    }

    public override void Freeze()
    {
        _active = true;
        _ramEnabled = true;
        Game = true;
        Exrom = false;
        Nmi = true;
    }

    public override void Reset()
    {
        base.Reset();
        _register = 0;
        _ramEnabled = false;
        _active = true;
        Nmi = false;
    }
}

/// <summary>Final Cartridge III: four 16 KB banks and its control register at IO2 $DFFF.</summary>
internal sealed class FinalCartridge3(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    private bool _registerEnabled = true;

    public override byte ReadIo1(byte offset) => Roml[Bank][0x1E00 + offset];

    public override byte ReadIo2(byte offset) => Roml[Bank][0x1F00 + offset];

    public override void WriteIo2(byte offset, byte value)
    {
        if (offset != 0xFF || !_registerEnabled) return;
        Bank = value & 3;
        Nmi = (value & 0x40) == 0;
        Game = (value & 0x20) == 0;
        Exrom = (value & 0x10) == 0;
        _registerEnabled = (value & 0x80) == 0;
    }

    public override void Freeze()
    {
        _registerEnabled = true;
        Nmi = true;
        Game = true;
    }

    public override void Reset()
    {
        base.Reset();
        _registerEnabled = true;
        Nmi = false;
        Game = true;
        Exrom = true;
    }
}

/// <summary>Fun Play / Power Play: $DE00 encodes one of sixteen 8 KB ROM bank numbers.</summary>
internal sealed class FunPlayCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override void WriteIo1(byte offset, byte value) => Bank = value & 0x39;
}

/// <summary>C64 Game System / System 3: any IO1 access selects the bank from its address.</summary>
internal sealed class C64GameSystemCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override byte ReadIo1(byte offset)
    {
        Bank = offset & 0x3F;
        return 0xFF;
    }

    public override void WriteIo1(byte offset, byte value) => Bank = offset & 0x3F;
}

/// <summary>Super Games: four 16 KB banks selected at IO2 $DF00.</summary>
internal sealed class SuperGamesCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    private bool _writeProtected;

    public override void WriteIo2(byte offset, byte value)
    {
        if (offset != 0 || _writeProtected) return;
        Bank = value & 0x03;
        Game = Exrom = (value & 0x04) == 0;
        _writeProtected = (value & 0x08) != 0;
    }

    public override void Reset()
    {
        base.Reset();
        _writeProtected = false;
        Game = Exrom = true;
    }
}

/// <summary>Dinamic: reads from IO1 select one of sixteen 8 KB ROM banks.</summary>
internal sealed class DinamicCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override byte ReadIo1(byte offset)
    {
        Bank = offset & 0x0F;
        return 0xFF;
    }
}

/// <summary>Warp Speed: 16 KB ROM with mirrored I/O window and IO1/IO2 enable controls.</summary>
internal sealed class WarpSpeedCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override byte ReadIo1(byte offset) => Roml[0][0x1E00 + offset];
    public override byte ReadIo2(byte offset) => Roml[0][0x1F00 + offset];

    public override void WriteIo1(byte offset, byte value) => Game = Exrom = true;
    public override void WriteIo2(byte offset, byte value) => Game = Exrom = false;

    public override void Reset()
    {
        base.Reset();
        Game = Exrom = true;
    }
}

/// <summary>Westermann Learning: any IO2 read disables its 16 KB ROM.</summary>
internal sealed class WestermannCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override byte ReadIo2(byte offset)
    {
        Game = Exrom = false;
        return 0xFF;
    }

    public override void Reset()
    {
        base.Reset();
        Game = Exrom = true;
    }
}

/// <summary>Rex Utility: IO2 reads select whether the 8 KB ROM is visible.</summary>
internal sealed class RexUtilityCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override byte ReadIo2(byte offset)
    {
        Game = offset >= 0xC0;
        return 0xFF;
    }
}

/// <summary>ZIPP-CODE 48: IO1 enables and IO2 disables its 8 KB ROM.</summary>
internal sealed class ZippCode48Cartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override byte ReadIo1(byte offset) { Exrom = false; Game = true; return Roml[0][0x1E00 + offset]; }
    public override byte ReadIo2(byte offset) { Exrom = false; Game = false; return 0xFF; }
}

/// <summary>Zaxxon: the low/high halves of ROML select one of two ROMH banks.</summary>
internal sealed class ZaxxonCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override byte ReadRoml(ushort offset)
    {
        Bank = (offset >> 12) & 1;
        return Roml[0][offset & 0x0FFF];
    }
}

/// <summary>Comal-80: writes to IO1 select one of four 16 KB ROM banks.</summary>
internal sealed class Comal80Cartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    public override byte ReadIo1(byte offset) => 0xFF;

    public override void WriteIo1(byte offset, byte value) => Bank = value & 3;
}

/// <summary>EasyFlash: dwa flash po 512 KB, 64 banki, rejestry DE00/DE02 i RAM w DF00.</summary>
internal sealed class EasyFlashCartridge(CrtImage image, byte[][] roml, byte[][] romh) : RomCartridge(image, roml, romh)
{
    private readonly byte[] _ram = new byte[0x100];
    private bool _led;

    public override bool Led => _led;

    public override void WriteIo1(byte offset, byte value)
    {
        if (offset == 0) Bank = value & 0x3F;
        else if (offset == 2)
        {
            _led = (value & 0x80) != 0;
            var mode = value & 0x07;
            if ((mode & 4) == 0)
            {
                Game = true; // Boot jumper: standard power-on mapping is Ultimax.
                Exrom = (mode & 2) != 0;
            }
            else
            {
                Game = (mode & 1) != 0;
                Exrom = (mode & 2) != 0;
            }
        }
    }

    public override byte ReadIo2(byte offset) => _ram[offset];
    public override void WriteIo2(byte offset, byte value) => _ram[offset] = value;

    public override void Reset()
    {
        base.Reset();
        _led = false;
        Game = true;
        Exrom = false;
    }
}

public static class C64Cartridges
{
    private static readonly int[] SupportedHardwareTypes = [0, 1, 3, 4, 5, 7, 8, 10, 11, 12, 15, 16, 17, 18, 19, 21, 32, 63];
    private static readonly int[] FunPlayBankIds = [0, 1, 8, 9, 16, 17, 24, 25, 32, 33, 40, 41, 48, 49, 56, 57];

    /// <summary>Numery typów CRT, których mapper jest zaimplementowany.</summary>
    public static ReadOnlySpan<int> SupportedTypes => SupportedHardwareTypes;

    public static IC64Cartridge Create(CrtImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.HardwareType == 3 && (image.Chips.Count != 4 || image.Chips.Any(static chip => chip.LoadAddress != 0x8000 || chip.Data.Length != 0x4000) || image.Chips.Select(static chip => chip.Bank).Order().Where((bank, index) => bank != index).Any()))
            throw new InvalidDataException("Final Cartridge III wymaga czterech pakietów CHIP po 16 KB pod $8000, z bankami 0–3.");
        if (image.HardwareType == 7 && (image.Chips.Count != 16 || image.Chips.Any(static chip => chip.LoadAddress != 0x8000 || chip.Data.Length != 0x2000) || !image.Chips.Select(static chip => chip.Bank).Order().SequenceEqual(FunPlayBankIds)))
            throw new InvalidDataException("Fun Play / Power Play wymaga szesnastu pakietów CHIP po 8 KB pod $8000 z bankami 0, 1, 8, 9, …, 56, 57.");
        if (image.HardwareType == 8 && (image.Chips.Count != 4 || image.Chips.Any(static chip => chip.LoadAddress != 0x8000 || chip.Data.Length != 0x4000) || image.Chips.Select(static chip => chip.Bank).Order().Where((bank, index) => bank != index).Any()))
            throw new InvalidDataException("Super Games wymaga czterech pakietów CHIP po 16 KB pod $8000, z bankami 0–3.");
        if (image.HardwareType == 17 && (image.Chips.Count != 16 || image.Chips.Any(static chip => chip.LoadAddress != 0x8000 || chip.Data.Length != 0x2000) || image.Chips.Select(static chip => chip.Bank).Order().Where((bank, index) => bank != index).Any()))
            throw new InvalidDataException("Dinamic wymaga szesnastu pakietów CHIP po 8 KB pod $8000, z bankami 0–15.");
        if (image.HardwareType == 16 && (image.Chips.Count != 1 || image.Chips[0].Bank != 0 || image.Chips[0].LoadAddress != 0x8000 || image.Chips[0].Data.Length != 0x4000))
            throw new InvalidDataException("Warp Speed wymaga jednego pakietu CHIP po 16 KB pod $8000.");
        if (image.HardwareType == 11 && (image.Chips.Count != 1 || image.Chips[0].Bank != 0 || image.Chips[0].LoadAddress != 0x8000 || image.Chips[0].Data.Length != 0x4000))
            throw new InvalidDataException("Westermann Learning wymaga jednego pakietu CHIP po 16 KB pod $8000.");
        if (image.HardwareType == 12 && (image.Chips.Count != 1 || image.Chips[0].Bank != 0 || image.Chips[0].LoadAddress != 0x8000 || image.Chips[0].Data.Length != 0x2000))
            throw new InvalidDataException("Rex Utility wymaga jednego pakietu CHIP po 8 KB pod $8000.");
        if (image.HardwareType == 63 && (image.Chips.Count != 1 || image.Chips[0].Bank != 0 || image.Chips[0].LoadAddress != 0x8000 || image.Chips[0].Data.Length != 0x2000))
            throw new InvalidDataException("ZIPP-CODE 48 wymaga jednego pakietu CHIP po 8 KB pod $8000.");
        if (image.HardwareType == 15 && (image.Chips.Count != 64 || image.Chips.Any(static chip => chip.LoadAddress != 0x8000 || chip.Data.Length != 0x2000) || image.Chips.Select(static chip => chip.Bank).Order().Where((bank, index) => bank != index).Any()))
            throw new InvalidDataException("C64 Game System / System 3 wymaga 64 pakietów CHIP po 8 KB pod $8000, z bankami 0–63.");
        if (image.HardwareType == 18 && (image.Chips.Count != 3 || !image.Chips.Any(static chip => chip.Bank == 0 && chip.LoadAddress == 0x8000 && chip.Data.Length == 0x1000) || !image.Chips.Any(static chip => chip.Bank == 0 && chip.LoadAddress == 0xA000 && chip.Data.Length == 0x2000) || !image.Chips.Any(static chip => chip.Bank == 1 && chip.LoadAddress == 0xA000 && chip.Data.Length == 0x2000)))
            throw new InvalidDataException("Zaxxon wymaga stałego pakietu 4 KB w banku 0 pod $8000 oraz dwóch pakietów ROMH po 8 KB w bankach 0 i 1 pod $A000.");
        if (image.HardwareType == 21 && (image.Chips.Count != 4 || image.Chips.Any(static chip => chip.LoadAddress != 0x8000 || chip.Data.Length != 0x4000) || image.Chips.Select(static chip => chip.Bank).Order().Where((bank, index) => bank != index).Any()))
            throw new InvalidDataException("Comal-80 wymaga czterech pakietów CHIP po 16 KB pod $8000, z bankami 0–3.");
        if (image.HardwareType == 32 && (image.Chips.Count != 128 || image.Chips.Any(static chip => chip.ChipType != 2 || chip.Data.Length != 0x2000 || chip.LoadAddress is not (0x8000 or 0xA000) || chip.Bank >= 64) || Enumerable.Range(0, 64).Any(bank => image.Chips.Count(chip => chip.Bank == bank && chip.LoadAddress == 0x8000) != 1 || image.Chips.Count(chip => chip.Bank == bank && chip.LoadAddress == 0xA000) != 1)))
            throw new InvalidDataException("EasyFlash wymaga 64 banków po dwa pakiety FLASH (typ 2) po 8 KB: ROML pod $8000 i ROMH pod $A000.");
        var bankCount = image.Chips.Max(static chip => chip.Bank) + 1;
        var roml = new byte[bankCount][];
        var romh = new byte[bankCount][];
        for (var bank = 0; bank < bankCount; bank++)
        {
            roml[bank] = Enumerable.Repeat((byte)0xFF, 0x2000).ToArray();
            romh[bank] = Enumerable.Repeat((byte)0xFF, 0x2000).ToArray();
        }
        foreach (var chip in image.Chips)
        {
            switch (chip.LoadAddress)
            {
                case 0x8000:
                    chip.Data.AsSpan(0, Math.Min(chip.Data.Length, 0x2000)).CopyTo(roml[chip.Bank]);
                    if (chip.Data.Length == 0x4000) chip.Data.AsSpan(0x2000).CopyTo(romh[chip.Bank]);
                    break;
                case 0xF000: // 4 KB Ultimax: pod $F000 z lustrem pod $E000
                    chip.Data.CopyTo(romh[chip.Bank], 0x1000);
                    chip.Data.CopyTo(romh[chip.Bank], 0);
                    break;
                default: // $A000 / $E000
                    chip.Data.CopyTo(romh[chip.Bank], 0);
                    break;
            }
        }
        RomCartridge cartridge = image.HardwareType switch
        {
            0 => new NormalCartridge(image, roml, romh),
            1 => new ActionReplayCartridge(image, roml, romh),
            3 => new FinalCartridge3(image, roml, romh),
            4 => new SimonsBasicCartridge(image, roml, romh),
            5 => new OceanCartridge(image, roml, romh),
            7 => new FunPlayCartridge(image, roml, romh),
            8 => new SuperGamesCartridge(image, roml, romh),
            10 => new EpyxFastLoadCartridge(image, roml, romh),
            11 => new WestermannCartridge(image, roml, romh),
            12 => new RexUtilityCartridge(image, roml, romh),
            15 => new C64GameSystemCartridge(image, roml, romh),
            16 => new WarpSpeedCartridge(image, roml, romh),
            17 => new DinamicCartridge(image, roml, romh),
            18 => new ZaxxonCartridge(image, roml, romh),
            19 => new MagicDeskCartridge(image, roml, romh),
            21 => new Comal80Cartridge(image, roml, romh),
            32 => new EasyFlashCartridge(image, roml, romh),
            63 => new ZippCode48Cartridge(image, roml, romh),
            _ => throw new InvalidDataException($"Nieobsługiwany typ kartridża {image.HardwareType} ({CrtFile.TypeName(image.HardwareType)}). Obsługiwane: {string.Join(", ", SupportedHardwareTypes.Select(static type => $"{type} ({CrtFile.TypeName(type)})"))}.")
        };
        cartridge.Reset();
        return cartridge;
    }
}
