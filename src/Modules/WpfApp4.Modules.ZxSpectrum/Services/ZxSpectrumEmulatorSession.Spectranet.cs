using System.IO;
using System.Net;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Services;

namespace WpfApp4.Modules.ZxSpectrum.Services;

public sealed partial class ZxSpectrumEmulatorSession
{
    private const string SpectranetRomFile = "spectranet.rom";

    // The same setting as the network modem: it lets emulated devices call this computer.
    private const string AllowLocalTargetsKey = "SerialDevices:AllowLocalTargets";

    private readonly bool _allowLocalTargets;
    private ZxSpectranet? _spectranet;
    private byte[]? _spectranetFlash;
    private bool _spectranetFlashProbed;
    private bool _isSpectranetAttached;

    public bool HasSpectranetRom
    {
        get
        {
            lock (_sync)
            {
                return ProbeSpectranetFlashUnsafe() is not null;
            }
        }
    }

    /// <summary>Like Interface 1, the card is offered on the 16K, 48K, Spectrum+ and 128K; the others are untested.</summary>
    public bool ModelSupportsSpectranet => ModelSupportsInterface1;

    public bool IsSpectranetAttached
    {
        get
        {
            lock (_sync)
            {
                return _isSpectranetAttached;
            }
        }

        set
        {
            lock (_sync)
            {
                _isSpectranetAttached = value;
                ApplySpectranetUnsafe();
            }
        }
    }

    /// <summary>Null while no card is fitted to the machine.</summary>
    public SpectranetStatus? SpectranetStatus
    {
        get
        {
            lock (_sync)
            {
                return IsSpectranetActiveUnsafe() && _spectranet is { } card
                    ? new SpectranetStatus(card.IsPaged, card.IsFlashModified,
                        [.. card.Network.Sockets.Select(static socket => $"{socket.Index}: {socket.State}{(socket.Remote is null ? "" : " " + socket.Remote)}")])
                    : null;
            }
        }
    }

    /// <summary>Replaces the image read from roms/zxspectrum; null means no image. For tests.</summary>
    public void SetSpectranetFlash(byte[]? flash)
    {
        lock (_sync)
        {
            _spectranetFlash = flash;
            _spectranetFlashProbed = true;
            _spectranet?.Dispose();
            _spectranet = null;
            ApplySpectranetUnsafe();
        }
    }

    public bool PressSpectranetNmi()
    {
        lock (_sync)
        {
            if (!IsSpectranetActiveUnsafe() || _spectranet is null || _built is null) return false;
            _spectranet.PressNmi();
            return true;
        }
    }

    private bool IsSpectranetActiveUnsafe() =>
        _isSpectranetAttached && ModelSupportsSpectranet && !IsInterface1ActiveUnsafe() && ProbeSpectranetFlashUnsafe() is not null;

    private void ApplySpectranetUnsafe()
    {
        ZxBus? bus = _built is not null && _built.Devices.TryGetValue("bus", out IDevice? device) ? device as ZxBus : null;
        if (IsSpectranetActiveUnsafe())
        {
            // One card for the life of the session, so what its firmware wrote to the flash survives a rebuilt machine.
            _spectranet ??= new ZxSpectranet(_spectranetFlash!, new ZxW5100(CreateAddressFilter()));
            if (bus is not null) bus.Spectranet = _spectranet;
        }
        else
        {
            _spectranet?.Network.Reset(); // closes its connections
            if (bus is not null) bus.Spectranet = null;
        }
    }

    // A state holds neither the card's memory nor its connections.
    private void RefuseStateWithSpectranetUnsafe()
    {
        if (IsSpectranetActiveUnsafe())
        {
            throw new ZxException(new ZxError("Zx_ErrorStateSpectranet"));
        }
    }

    private Func<IPAddress, bool> CreateAddressFilter()
    {
        if (_allowLocalTargets) return static _ => false;
        HashSet<IPAddress> own = HostNetworkPolicy.LocalAddresses();
        return address => HostNetworkPolicy.IsLocalTarget(address, own);
    }

    private byte[]? ProbeSpectranetFlashUnsafe()
    {
        if (!_spectranetFlashProbed)
        {
            _spectranetFlashProbed = true;
            string? path = FindRomFile("zxspectrum", SpectranetRomFile);
            if (IsValidRomFile(path, ZxSpectranet.FlashLength))
            {
                try
                {
                    _spectranetFlash = File.ReadAllBytes(path!);
                }
                catch (IOException)
                {
                    _spectranetFlash = null;
                }
            }
        }

        return _spectranetFlash;
    }
}
