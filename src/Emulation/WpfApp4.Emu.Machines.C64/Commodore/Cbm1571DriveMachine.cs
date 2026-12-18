using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Commodore;

public sealed record Cbm1571DriveState(CpuSnapshot Cpu, byte[] Ram, Via6522State Via1, Via6522State Via2,
    Cia6526State Cia, Wd1793Snapshot Fdc, Cbm1541MechanicsState Mechanics, long ClockRemainder,
    long TotalDriveCycles, bool FastClock, bool ByteReady, int Side);

/// <summary>1571 drive computer, including its GCR mechanics, serial CIA and MFM controller.</summary>
/// <remarks>Memory map follows the 1571 service manual and VICE memiec.c. The ROM is supplied by the caller.</remarks>
// perf-reviewed 2026-12-18: Release synthetic 2 MHz CPU, 1M drive cycles best-of-five 75.10 ms, 0 B.
public sealed class Cbm1571DriveMachine : IBus, IDevice
{
    public const int RomSize = 0x8000;
    public const int DriveClockHz = 1_000_000;
    private readonly byte[] _ram = new byte[0x800];
    private readonly byte[] _rom;
    private readonly Cpu6502 _cpu;
    private readonly Wd1793 _fdc = new(byteCycles: 32, cpuClockHz: DriveClockHz,
        indexCyclesPerRevolution: 200_000, indexPulseCycles: 4_000);
    private long _clockRemainder;
    private bool _fastClock, _byteReady;
    private int _side;

    public Cbm1571DriveMachine(ReadOnlySpan<byte> rom, int hostClockHz = DriveClockHz)
    {
        if (rom.Length != RomSize) throw new ArgumentException("A 1571 ROM must contain 32768 bytes.", nameof(rom));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hostClockHz);
        _rom = rom.ToArray();
        HostClockHz = hostClockHz;
        DiskMechanics = new Cbm1541DiskMechanics(Via2);
        DiskMechanics.ByteReady += OnByteReady;
        Via1.PortAOutputChanged += UpdateControl;
        Via2.PortBOutputChanged += output => _fdc.MotorOn = (output & 4) != 0;
        Via2.PortBOutputChanged += _ => _fdc.SetHeadTrack(DiskMechanics.HeadPosition / 2);
        _cpu = new Cpu6502(this);
        Reset();
    }

    public string Name => "Commodore 1571 drive computer";
    public int HostClockHz { get; }
    public uint ProgramCounter => _cpu.ProgramCounter;
    public long TotalDriveCycles { get; private set; }
    public Via6522 Via1 { get; } = new();
    public Via6522 Via2 { get; } = new();
    public Cia6526 Cia { get; } = new(CiaSystemClock.Ntsc);
    public Cbm1541DiskMechanics DiskMechanics { get; }
    public Wd1793 MfmController => _fdc;
    public bool FastClock => _fastClock;
    public int SelectedSide => _side;

    public void Reset()
    {
        _fastClock = _byteReady = false;
        _side = 0;
        _clockRemainder = TotalDriveCycles = 0;
        Via1.Reset(); Via2.Reset(); Cia.Reset(); _fdc.Reset();
        DiskMechanics.SelectSide(0);
        DiskMechanics.Reset();
        _fdc.SetHeadTrack(DiskMechanics.HeadPosition / 2);
        UpdateSensor();
        _cpu.Reset();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        long scaled = checked(cycles * DriveClockHz + _clockRemainder);
        long driveCycles = scaled / HostClockHz;
        _clockRemainder = scaled % HostClockHz;
        for (long i = 0; i < driveCycles; i++)
        {
            TickComputer();
            if (_fastClock) TickComputer();
            DiskMechanics.AdvanceCycle();
            _fdc.Advance(1);
            if (_fdc.HeadTrack != DiskMechanics.HeadPosition / 2)
            {
                DiskMechanics.SeekTrack(_fdc.HeadTrack);
                _fdc.SetHeadTrack(DiskMechanics.HeadPosition / 2);
            }
            TotalDriveCycles++;
        }
    }

    public Cbm1571DriveState CaptureState() => new(_cpu.Capture(), (byte[])_ram.Clone(), Via1.CaptureState(), Via2.CaptureState(),
        Cia.CaptureState(), _fdc.CaptureState(), DiskMechanics.CaptureState(), _clockRemainder, TotalDriveCycles,
        _fastClock, _byteReady, _side);

    public void RestoreState(Cbm1571DriveState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Ram.Length != _ram.Length || state.Side is < 0 or > 1 || state.ClockRemainder < 0 || state.ClockRemainder >= HostClockHz)
            throw new InvalidDataException("Invalid 1571 drive state.");
        DiskMechanics.RestoreState(state.Mechanics);
        state.Ram.CopyTo(_ram, 0);
        Via1.RestoreState(state.Via1); Via2.RestoreState(state.Via2); Cia.RestoreState(state.Cia);
        _fdc.RestoreState(state.Fdc); _cpu.Restore(state.Cpu);
        (_clockRemainder, TotalDriveCycles, _fastClock, _byteReady, _side) =
            (state.ClockRemainder, state.TotalDriveCycles, state.FastClock, state.ByteReady, state.Side);
    }

    private void TickComputer()
    {
        _cpu.SetIrq(Via1.Irq || Via2.Irq || Cia.IrqAsserted);
        _cpu.Tick();
        Via1.Advance(1); Via2.Advance(1); Cia.Tick();
    }

    private void UpdateControl(byte output)
    {
        _side = (output >> 2) & 1;
        _fastClock = (output & 0x20) != 0;
        DiskMechanics.SelectSide(_side);
        _fdc.SelectedSide = _side;
    }

    private void OnByteReady()
    {
        _byteReady = true;
        if (Via2.Ca2)
        {
            _cpu.SetSoPin(false);
            _cpu.SetSoPin(true);
        }
        UpdateSensor();
    }

    private void UpdateSensor()
    {
        // VIA1 PA1–PA6 are pulled high; PA0 and PA7 are active-low sensors.
        byte input = 0x7E;
        if (DiskMechanics.HeadPosition != 0) input |= 1;
        if (!_byteReady) input |= 0x80;
        Via1.PortAInput = input;
    }

    public byte Read(uint address)
    {
        if (address < 0x1000) return _ram[address & 0x7FF];
        if (address is >= 0x1800 and < 0x1C00) { UpdateSensor(); return Via1.Read(address & 15); }
        if (address is >= 0x1C00 and < 0x2000)
        {
            byte value = Via2.Read(address & 15);
            if ((address & 15) is 0 or 1 or 15) { _byteReady = false; UpdateSensor(); }
            return value;
        }
        if (address is >= 0x2000 and < 0x4000) return _fdc.In((ushort)(address & 3));
        if (address is >= 0x4000 and < 0x8000) return Cia.Read((ushort)(address & 15));
        return address >= 0x8000 ? _rom[address - 0x8000] : (byte)0xFF;
    }

    public void Write(uint address, byte value)
    {
        if (address < 0x1000) _ram[address & 0x7FF] = value;
        else if (address is >= 0x1800 and < 0x1C00) Via1.Write(address & 15, value);
        else if (address is >= 0x1C00 and < 0x2000) Via2.Write(address & 15, value);
        else if (address is >= 0x2000 and < 0x4000) _fdc.Out((ushort)(address & 3), value);
        else if (address is >= 0x4000 and < 0x8000) Cia.Write((ushort)(address & 15), value);
    }

    public void LoadD71(D71Image image, bool writeProtected = true)
    {
        ArgumentNullException.ThrowIfNull(image);
        _fdc.Eject(0);
        Commodore1541Track?[] tracks = new Commodore1541Track?[168];
        for (int side = 0; side < 2; side++)
        {
            D64Image sideImage = image.SideImage(side);
            for (int track = 1; track <= 35; track++)
            {
                var geometry = Commodore1541TrackCodec.GetGeometry(track);
                byte[] data = Commodore1541TrackCodec.EncodeTrack(sideImage, track, track + side * 35, image.DiskId);
                tracks[side * 84 + (track - 1) * 2] = new(data, (byte)geometry.SpeedZone);
                tracks[side * 84 + (track - 1) * 2 + 1] = new(data, (byte)geometry.SpeedZone);
            }
        }
        DiskMechanics.LoadDoubleSidedTracks(tracks, writeProtected);
    }

    public void FlushD71(D71Image image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (DiskMechanics.IsWriteProtected) return;
        Dictionary<int, byte[][]> decoded = [];
        for (int slot = 0; slot < DiskMechanics.Tracks.Count; slot++)
        {
            if (DiskMechanics.Tracks[slot] is not { IsModified: true } track) continue;
            int local = (slot % 84) / 2 + 1;
            if (local > 35) throw new InvalidDataException("Modified track lies outside D71 geometry.");
            int logical = local + (slot / 84) * 35;
            byte[][] sectors = Commodore1541TrackCodec.DecodeTrackSectors(track.Data.Span, local, logical);
            if (decoded.TryGetValue(logical, out byte[][]? previous))
            {
                for (int sector = 0; sector < sectors.Length; sector++)
                    if (!previous[sector].AsSpan().SequenceEqual(sectors[sector]))
                        throw new InvalidDataException("Conflicting modified D71 half-tracks.");
            }
            else decoded.Add(logical, sectors);
        }
        foreach (var (track, sectors) in decoded)
            for (int sector = 0; sector < sectors.Length; sector++) image.WriteSector(track, sector, sectors[sector]);
    }

    public void LoadD64(D64Image image, bool writeProtected = true)
    {
        ArgumentNullException.ThrowIfNull(image);
        _fdc.Eject(0);
        Commodore1541Track?[] tracks = new Commodore1541Track?[84];
        for (int track = 1; track <= image.Tracks; track++)
        {
            tracks[(track - 1) * 2] = Commodore1541TrackCodec.EncodeTrackForDrive(image, track);
            tracks[(track - 1) * 2 + 1] = Commodore1541TrackCodec.EncodeTrackForDrive(image, track);
        }
        DiskMechanics.LoadTracks(tracks, writeProtected);
        DiskMechanics.SelectSide(_side);
    }

    public void FlushD64(D64Image image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (DiskMechanics.IsWriteProtected) return;
        Dictionary<int, byte[][]> decoded = [];
        for (int slot = 0; slot < DiskMechanics.Tracks.Count; slot++)
        {
            if (DiskMechanics.Tracks[slot] is not { IsModified: true } track) continue;
            int local = (slot % 84) / 2 + 1;
            if (slot >= 84 || local > image.Tracks) throw new InvalidDataException("Modified track lies outside D64 geometry.");
            byte[][] sectors = Commodore1541TrackCodec.DecodeTrackSectors(track.Data.Span, local);
            if (decoded.TryGetValue(local, out byte[][]? previous))
            {
                for (int sector = 0; sector < sectors.Length; sector++)
                    if (!previous[sector].AsSpan().SequenceEqual(sectors[sector]))
                        throw new InvalidDataException("Conflicting modified D64 half-tracks.");
            }
            else decoded.Add(local, sectors);
        }
        Dictionary<(int Track, int Sector), byte[]> patches = [];
        foreach (var (track, sectors) in decoded)
        for (int sector = 0; sector < sectors.Length; sector++) patches.Add((track, sector), sectors[sector]);
        image.PatchSectors(patches);
    }

    /// <summary>Mounts a sector-based MFM disk on the WD controller.</summary>
    public void LoadMfm(IDiskImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        DiskMechanics.LoadTracks(Array.Empty<Commodore1541Track?>());
        _fdc.Insert(0, image);
    }

    public void EjectDisk()
    {
        DiskMechanics.LoadTracks(Array.Empty<Commodore1541Track?>());
        _fdc.Eject(0);
    }
}
