using WpfApp4.Emu.ChipDemos.Demos;
using WpfApp4.Emu.ChipDemos.Picture;
using WpfApp4.Emu.ChipDemos.Tools;

namespace WpfApp4.Emu.ChipDemos;

/// <summary>Jedyne źródło listy dem. Etap 1 (T13.04): timery i porty PC oraz wspólne 65xx. Etap 3a (T13.13): rodzina IBM PC (PIC, DMA, UART, KBC, CMOS, FDC, CRTC, Covox, Sound Blaster); etap 3c (T13.11): CIA, VIC-II, SID, 6502/6809 i PET CRTC; testery rejestrów dla każdego wpisu w <see cref="ChipCatalog"/>.</summary>
public static class ChipDemoCatalog
{
    public static IReadOnlyList<Func<ChipDemo>> Factories { get; } =
    [
        static () => new Pit8253ModesDemo(), static () => new PcSpeakerDemo(), static () => new Ppi8255PortsDemo(),
        static () => new Via6522TimersDemo(), static () => new Pia6820ControlLinesDemo(),
        static () => new Pic8259IrqChainDemo(), static () => new PicCascadeDemo(),
        static () => new Dma8237Demo(), static () => new Dma16BitDemo(),
        static () => new Uart8250Demo(),
        static () => new Kbc8042Demo(),
        static () => new Cmos146818Demo(),
        static () => new Fdc765Demo(), static () => new IdeControllerDemo(), static () => new Ne2000Demo(), static () => new Wd1793Demo(), static () => new Acia6551Demo(), static () => new Mc6850AciaDemo(), static () => new Mfp68901Demo(), static () => new AtariStShifterDemo(), static () => new LisaMmuDemo(), static () => new AmigaAgnusDemo(), static () => new MegaDriveVdpDemo(), static () => new MegaDriveAudioDemo(), static () => new Z80PioSioDemo(), static () => new SuperPet6702Demo(), static () => new Tms9918Demo(), static () => new Zx8302Demo(), static () => new ZxW5100Demo(), static () => new ZxUlaDemo(), static () => new Vic6560Demo(), static () => new CpcGateArrayDemo(), static () => new Ted7360Demo(), static () => new Zx8301VideoDemo(), static () => new AmigaCia8520Demo(), static () => new SerialLineUartDemo(),
        static () => new Crtc6545Demo(),
        static () => new CovoxDemo(),
        static () => new SoundBlasterDemo(),
        static () => new AyTonesDemo(), static () => new AyEnvelopesDemo(), static () => new AyTuneDemo(),
        static () => new AdLibOpl2Demo(),
        static () => new Cia6526TimersDemo(), static () => new Cia6526TodDemo(), static () => new Cia6526SerialDemo(), static () => new Cia6526JoystickDemo(),
        static () => new VicIIRasterDemo(), static () => new VicIISpritesDemo(), static () => new VicIIModesDemo(),
        static () => new SidVoicesDemo(), static () => new SidFilterDemo(), static () => new SidDigiDemo(), static () => new SidPotsDemo(),
        static () => new Via6522ShiftHandshakeDemo(), static () => new Pia6820LinkDemo(),
        static () => new Cpu6809AluDemo(), static () => new PetCrtc80Demo(),
        static () => new AtariAnticDemo(), static () => new AtariChipDemo("gtia"), static () => new AtariChipDemo("pokey"),
        static () => new AtariPokeyAudioDemo(), static () => new AtariPokeyTimersDemo(),
        static () => new AmigaPaulaDemo(), static () => new AmigaDeniseDemo(), static () => new AmigaPaulaSerialDemo(),
        ..PictureModeCatalog.Chips.Select(static chip => (Func<ChipDemo>)(() => new PicturePreviewDemo(chip.Key, chip.Chip, chip.Group, chip.Modes))),
        ..ChipCatalog.All.Select(static entry => (Func<ChipDemo>)(() => new RegisterTesterDemo(entry))),
    ];

    public static IReadOnlyList<ChipDemo> CreateAll() => Factories.Select(static factory => factory()).ToArray();
}
