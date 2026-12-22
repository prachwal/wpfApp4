using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc;

public static class PcMachine
{
    public const string ProfileName = "ibm-pc-5150";
    /// <summary>Zegar IBM PC 5150 i zegar bazowy układów (PIT, PPI, CRTC, UART). Inny zegar CPU (PS/2 25/30: 8 MHz) ustawia profil.</summary>
    public const long ClockHz = 4_772_727;

    /// <summary>Składa IBM PC 5150 (8088 przy 4,77 MHz) albo PS/2 25/30 (8086 przy zegarze profilu) z podanym BIOS-em (8 KiB GLaBIOS, 40 KiB lub 64 KiB).</summary>
    /// <param name="egaOptionRom">Opcjonalny option ROM EGA (sygnatura 55 AA, 512 B–32 KiB), mapowany pod C0000h; wymaga <see cref="PcHardware.EgaAdapter"/>.</param>
    /// <param name="xtIdeRom">Opcjonalny option ROM XT-IDE (do 8 KiB, pod adresem z <see cref="PcHardware.XtIdeRomAddress"/>); wymaga <see cref="PcHardware.XtIde"/>.</param>
    public static BuiltMachine Create(MachineProfile profile, ReadOnlyMemory<byte> bios, PcHardware? hardware = null, ReadOnlyMemory<byte> egaOptionRom = default,
        ReadOnlyMemory<byte> xtIdeRom = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        hardware ??= PcHardware.Full;
        if (!string.Equals(profile.Cpu, "8086", StringComparison.OrdinalIgnoreCase))
            throw new ProfileException($"Profil '{profile.Name}' IBM PC 5150 wymaga CPU 8086.");
        if (profile.CpuClockHz <= 0)
            throw new ProfileException($"Profil '{profile.Name}' wymaga dodatniego CpuClockHz.");
        var cpuClockHz = profile.CpuClockHz;
        var egaRom = egaOptionRom.IsEmpty ? null : MapEgaOptionRom(egaOptionRom.Span, hardware.EgaAdapter || hardware.McgaAdapter);
        if (!xtIdeRom.IsEmpty && !hardware.XtIde) throw new ProfileException("Option ROM XT-IDE wymaga zainstalowanej karty XT-IDE.");

        var video = new PcVideo();
        var pic = new Pic8259();
        var pit = new Pit8253();
        var ppi = new Ppi8255(ibm5150: !hardware.Ps2Planar, xtSwitches: hardware.XtSwitches)
        {
            Sw1 = PcSwitches.Sw1(hardware, egaRom is not null),
            Sw2 = PcSwitches.Sw2(hardware),
        };
        if (hardware.Ps2Planar)
        {
            ppi.Out(3, 0x99); // Internal FIFO and speaker latch; the planar is not an 8255.
            ppi.PortAInput = 0;
        }
        var cgaCrtc = new Crtc6545(fixedVerticalSyncWidth: true);
        var mdaCrtc = new Crtc6545();
        var bus = new PcBus(MapBiosImage(bios.Span), video, pic, pit, ppi, cgaCrtc, mdaCrtc, hardware.RamKb * 1024, hardware.MdaAdapter, hardware.HerculesAdapter,
            hardware.EgaAdapter, egaRom ?? default, hardware.XtIde, xtIdeRom.Span, hardware.XtIdeRomAddress, hardware.AdLib, hardware.SoundBlaster,
            hardware.Covox, hardware.Lpt1, hardware.GameJoystick, hardware.Com1, hardware.SerialMouse, hardware.LptPrinter, vgaAdapterPresent: hardware.VgaAdapter, cpuClockHz: cpuClockHz, atCompatibleFdc: hardware.AtCompatibleFdc, mcgaPresent: hardware.McgaAdapter,
            soundBlasterJumpers: hardware.SoundBlasterJumpers, com1Jumpers: hardware.Com1Jumpers, lpt1Jumpers: hardware.Lpt1Jumpers,
            com2Present: hardware.Com2, com2Jumpers: hardware.Com2Jumpers, serialMouseOnCom2: hardware.SerialMouseOnCom2, virtMousePresent: hardware.VirtMouse,
            timing: hardware.ExactTiming ? hardware.Timing : null, ps2Planar: hardware.Ps2Planar);
        // Magnetofon: silnik to PB3 portu 61h (0 = włączony), dane wejściowe to PC4, a dane wyjściowe to wyjście kanału 2 PIT
        // (wzór: wpf-app PcMachine.cs:63). Taśma liczy od zegara 4,77 MHz, tak jak magistrala.
        if (hardware.Cassette)
            bus.Cassette = new CassetteDeck(() => (ppi.PortB & 0x08) == 0, level => ppi.SetPortCInput(4, level), () => pit.Channel2Output, PcMachine.ClockHz, "CAS");
        // 8088 ma 8-bitową magistralę, 8086 ma 16-bitową. Prefetch włącza ExactTiming.
        var cpu = new Cpu8086(bus, bus, is8088: hardware.Is8088, exactTimingEnabled: hardware.ExactTiming);
        bus.AttachCpu(cpu);
        if (hardware.Coprocessor)
        {
            var fpu = new Fpu8087(new Fpu8087State(), bus, cpu);
            cpu.AttachCoprocessor(fpu);
            bus.AttachCoprocessor(fpu);
        }
        var speaker = bus.Speaker;
        // Magistrala jest jedynym IAudioStreamSource maszyny: sumuje głośniczek, AdLib/SB i Covox.
        var machine = new Machine(cpu, bus, [bus], new MachineTiming(cpuClockHz), continueWhenHalted: true,
            useBusStalls: hardware.ExactTiming && hardware.Timing is not null);

        IFloppyDrive[] drives = hardware.DriveB
            ? [MakeDrive("A"), MakeDrive("B")]
            : [MakeDrive("A")];
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["video"] = bus.Ega is not null ? bus.Ega : bus.Mcga is not null ? bus.Mcga : video,
            ["pic"] = pic,
            ["pit"] = pit,
            ["ppi"] = ppi,
            ["crtc"] = cgaCrtc,
            ["mdaCrtc"] = mdaCrtc,
            ["speaker"] = speaker,
            ["post"] = bus.Post,
            ["floppy"] = new FloppyDriveSet(drives),
        };
        if (bus.XtIde is not null) devices["hdc"] = bus.XtIde;
        if (bus.AdLib is not null) devices["adlib"] = bus.AdLib;
        if (bus.SoundBlaster is not null) devices["sb"] = bus.SoundBlaster;
        if (bus.Covox is not null) devices["covox"] = bus.Covox;
        if (bus.GamePort is not null) devices["gameport"] = bus.GamePort;
        if (bus.Com1 is not null) devices["com1"] = bus.Com1;
        if (bus.Com2 is not null) devices["com2"] = bus.Com2;
        // "serial-line" is the port the session's SerialSocket serves; a port occupied by the serial mouse is excluded.
        Uart8250? hostSerial = bus.SerialMouse is null
            ? bus.Com1 ?? bus.Com2
            : hardware.SerialMouseOnCom2 ? bus.Com1 : bus.Com2;
        if (hostSerial is not null) devices["serial-line"] = hostSerial;
        if (bus.SerialMouse is not null) devices["serial-mouse"] = bus.SerialMouse;
        if (bus.LptPrinter is not null) devices["lpt1-printer"] = bus.LptPrinter;
        if (bus.Cassette is not null) devices["cassette"] = bus.Cassette;
        if (bus.VirtMouse is not null) devices["virtmouse"] = bus.VirtMouse;
        return new BuiltMachine(machine, devices);

        // Format rozpoznawany po rozmiarze obrazu (160 KB … 1,44 MB). Kontroler XT nie ma rejestru szybkości transmisji,
        // więc obrazy 720 KB i 1,44 MB działają z czasem 250 kb/s (bez wpływu na dane). PS/2 25/30: stacja 3,5″ 720 KB (80 ścieżek).
        FloppyDrive MakeDrive(string label) => hardware.Floppy35720
            ? new(bus.Fdc, label == "A" ? 0 : 1, label, FloppyFormats.IbmPcAt) { DriveStandard = "3,5″ · 720 KB" }
            : new(bus.Fdc, label == "A" ? 0 : 1, label, FloppyFormats.IbmPc) { DriveStandard = "5,25″ · 360 KB (obrazy 160 KB–1,44 MB)" };
    }

    private static byte[] MapBiosImage(ReadOnlySpan<byte> image)
    {
        if (image.Length == 0x10000) return image.ToArray();
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xFF);
        if (image.Length == 0xA000)
            image.CopyTo(bios.AsSpan(0x6000)); // 40 KiB BASIC-u i BIOS-u zajmuje F6000h–FFFFFh.
        else if (image.Length == 0x2000)
            image.CopyTo(bios.AsSpan(0xE000)); // 8 KiB BIOS-u zajmuje FE000h–FFFFFh.
        else
            throw new ProfileException($"BIOS IBM PC 5150 musi mieć 8 KiB, 40 KiB lub 64 KiB, otrzymano {image.Length} B.");
        return bios;
    }

    /// <summary>Option ROM EGA: sygnatura 55 AA, długość z bajtu 2 (×512 B), od 512 B do 32 KiB; dopełniany do 32 KiB (wpf-app PcMachine.cs:144-157).</summary>
    private static byte[] MapEgaOptionRom(ReadOnlySpan<byte> image, bool egaPresent)
    {
        if (!egaPresent) throw new ProfileException("ROM EGA wymaga zainstalowanej karty EGA.");
        if (image.Length < 3 || image[0] != 0x55 || image[1] != 0xAA)
            throw new ProfileException("Option ROM EGA musi zaczynać się sygnaturą 55 AA.");
        var size = image[2] * 512;
        if (size < 512 || size > 0x8000 || image.Length < size)
            throw new ProfileException("Option ROM EGA musi zajmować od 512 B do 32 KiB i mieścić się pod C0000h–C7FFFh.");
        var rom = new byte[0x8000];
        Array.Fill(rom, (byte)0xFF);
        image[..size].CopyTo(rom);
        return rom;
    }
}
