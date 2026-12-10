using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.Options;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;

namespace WpfApp4.Modules.Emulator.Services;

/// <summary>
/// Removable C64 devices (see <c>C64Expansions</c>): the second SID, the REU, the 1351 mouse and the light pen.
/// The SID and the REU are part of the built machine, so a change rebuilds it (a power cycle); the mouse and the
/// light pen plug into control port 1 of a running machine.
/// </summary>
public sealed partial class C64EmulatorSession
{
    /// <summary>REU sizes of the real units: 1700 (128 KB), 1764 (256 KB) and 1750 (512 KB).</summary>
    public static IReadOnlyList<int> ReuSizesKb { get; } = [128, 256, 512];

    /// <summary>The 1351 mouse and the light pen both sit in control port 1.</summary>
    private readonly C64Mouse1351 _mouse = new();
    private bool _mouseAttached;
    private bool _lightPenAttached;

    /// <summary>Address of the second SID ($D420, $D500 or $DE00), or null when it is not fitted.</summary>
    public ushort? SecondSidAddress { get; private set; }

    /// <summary>REU size in KB, or null when no REU is fitted.</summary>
    public int? ReuSizeKb { get; private set; }

    public bool MouseAttached => _mouseAttached;

    public bool LightPenAttached => _lightPenAttached;

    /// <summary>
    /// The expansion port can take an REU: no SwiftLink or Turbo232 interface, no RR-Net and no game cartridge.
    /// An REU already fitted counts as free, so its size can change.
    /// </summary>
    public bool ExpansionPortFree => !UsesExpansionPort(SerialInterface) && (InstalledCartridge is null or ReuCartridge);

    /// <summary>Changes the second SID's address (null removes it). Returns false for an address the C64 does not decode.</summary>
    public bool SetSecondSid(ushort? address)
    {
        lock (_sync)
        {
            if (address is { } value && value is not (0xD420 or 0xD500 or 0xDE00)) return false; // the addresses the SID board decodes
            if (address == SecondSidAddress) return true;
            EnsureInitializedUnsafe();
            RebuildUnsafe(Region, SidModel, DiskMode, SelectedRomSet, SerialInterface, address, ReuSizeKb, CiaRevision);
            return true;
        }
    }

    /// <summary>Fits an REU of the given size (null removes it). False for another size or a busy expansion port.</summary>
    public bool SetReu(int? sizeKb)
    {
        lock (_sync)
        {
            if (sizeKb is { } kb && !ReuSizesKb.Contains(kb)) return false;
            if (sizeKb == ReuSizeKb) return true;
            if (sizeKb is not null && !ExpansionPortFree) return false;
            EnsureInitializedUnsafe();
            RebuildUnsafe(Region, SidModel, DiskMode, SelectedRomSet, SerialInterface, SecondSidAddress, sizeKb, CiaRevision);
            return true;
        }
    }

    public bool SetMouseAttached(bool attached)
    {
        lock (_sync)
        {
            if (attached && _lightPenAttached) return false;
            _mouseAttached = attached;
            EnsureInitializedUnsafe();
            ApplyPointerStateUnsafe();
            return true;
        }
    }

    public bool SetLightPenAttached(bool attached)
    {
        lock (_sync)
        {
            if (attached && _mouseAttached) return false;
            _lightPenAttached = attached;
            EnsureInitializedUnsafe();
            ApplyPointerStateUnsafe();
            return true;
        }
    }

    /// <summary>Host mouse motion and left button for the 1351; false when it is not fitted.</summary>
    public bool MoveMouse(int deltaX, int deltaY, bool leftButton)
    {
        lock (_sync)
        {
            if (!_mouseAttached) return false;
            EnsureInitializedUnsafe();
            _ = _mouse.Move(deltaX, deltaY);
            _ = _mouse.SetLeftButton(leftButton);
            ApplyPointerStateUnsafe();
            return true;
        }
    }

    /// <summary>Light pen on a pixel of the visible picture and its button; false when it is not fitted.</summary>
    public bool SetLightPen(int x, int y, bool pressed)
    {
        lock (_sync)
        {
            if (!_lightPenAttached) return false;
            EnsureInitializedUnsafe();
            if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not IC64LightPenInput pen) return false;
            if (pressed) _ = pen.TriggerLightPenAtVisiblePixel(x, y); // the pen latches the raster position only while its button is down
            pen.SetLightPenButton(pressed);
            return true;
        }
    }

    /// <summary>The same machine build as a region or SID change; RR-Net is carried over, REU and SID 2 are fitted fresh.</summary>
    private void RebuildUnsafe(TvStandard region, SidModel sidModel, DiskEmulationMode diskMode, C64RomSetProfile romSet,
        C64SerialInterface serialInterface, ushort? secondSidAddress, int? reuSizeKb, Cia6526Revision ciaRevision)
    {
        if (WiC64Attached && serialInterface is C64SerialInterface.UserPort or C64SerialInterface.Up9600)
            throw new InvalidOperationException("Port użytkownika jest zajęty przez WiC64.");
        if (_printer is not null && diskMode == DiskEmulationMode.Exact1541)
            throw new InvalidOperationException("Magistrala IEC w trybie dokładnego 1541 nie obsługuje drukarki.");
        var rrNet = InstalledCartridge as RrNetCartridge;
        if (rrNet is not null && UsesExpansionPort(serialInterface))
            throw new InvalidOperationException("Gniazdo kartridża jest zajęte przez RR-Net.");
        if (reuSizeKb is not null && UsesExpansionPort(serialInterface))
            throw new InvalidOperationException("Gniazdo kartridża jest zajęte przez REU.");
        BuiltMachine next = CreateMachine(region, sidModel, diskMode, romSet, serialInterface,
            WiC64Attached, secondSidAddress, reuSizeKb, ciaRevision, out bool usingRealRoms, out string romSource);
        if (rrNet is not null) ((IC64ExpansionPort)next.Devices["bus"]).Insert(rrNet.Reconnect());
        DetachNetworkDevicesUnsafe();
        _built = next;
        AttachPrinterUnsafe();
        ApplyPointerStateUnsafe();
        Region = region;
        SidModel = sidModel;
        CiaRevision = ciaRevision;
        DiskMode = diskMode;
        SelectedRomSet = romSet;
        SerialInterface = serialInterface;
        SecondSidAddress = secondSidAddress;
        ReuSizeKb = reuSizeKb;
        UsingRealRoms = usingRealRoms;
        RomSourceDescription = romSource;
        TotalCycles = 0;
    }

    /// <summary>Puts the 1351's counters (or nothing) on control port 1 and releases the pen's button when the pen is out.</summary>
    private void ApplyPointerStateUnsafe()
    {
        if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev)) return;
        if (dev is IPaddleInput paddle) paddle.SetPaddle(ControlPort, _mouseAttached ? _mouse.State : PaddleState.Disconnected);
        if (!_lightPenAttached && dev is IC64LightPenInput pen) pen.SetLightPenButton(false);
    }

    private const int ControlPort = 1;
}
