using System.Diagnostics.CodeAnalysis;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>Cycle-stepped 1541 computer core. IEC wiring and disk mechanics are supplied separately.</summary>
public sealed class Cbm1541DriveMachine : IBus, IDevice
{
    public const int DriveClockHz = 1_000_000;
    public const int RamSize = 0x0800;
    public const int RomSize = 0x4000;

    private readonly byte[] _ram = new byte[RamSize];
    private readonly byte[] _rom;
    private readonly Cpu6502 _cpu;
    private long _clockRemainder;

    public Cbm1541DriveMachine(ReadOnlySpan<byte> rom, int hostClockHz = DriveClockHz)
    {
        if (rom.Length != RomSize) throw new ArgumentException($"1541 ROM must be {RomSize} bytes.", nameof(rom));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hostClockHz);
        _rom = rom.ToArray();
        HostClockHz = hostClockHz;
        Via1 = new Via6522();
        Via2 = new Via6522();
        DiskMechanics = new Cbm1541DiskMechanics(Via2);
        _cpu = new Cpu6502(this);
        DiskMechanics.ByteReady += OnDiskByteReady;
        Reset();
    }

    public string Name => "Commodore 1541 drive computer";
    public int HostClockHz { get; }
    public uint ProgramCounter => _cpu.ProgramCounter;
    public long TotalDriveCycles { get; private set; }
    public Via6522 Via1 { get; }
    public Via6522 Via2 { get; }
    public Cbm1541DiskMechanics DiskMechanics { get; }
    public event Action<uint, byte>? Via2RegisterWritten;

    public void Reset()
    {
        Via1.Reset();
        Via2.Reset();
        DiskMechanics.Reset();
        _clockRemainder = 0;
        TotalDriveCycles = 0;
        _cpu.Reset();
    }

    private void OnDiskByteReady()
    {
        if (!Via2.Ca2) return;
        _cpu.SetSoPin(false);
        _cpu.SetSoPin(true);
    }

    [SuppressMessage("Naming", "CA1725", Justification = "Nazwa parametru zgodna z kontraktem zegara; zmiana nazwy zerwałaby czytelność API.")]

    public void Advance(long hostCycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(hostCycles);
        var scaled = checked(hostCycles * DriveClockHz + _clockRemainder);
        var driveCycles = scaled / HostClockHz;
        _clockRemainder = scaled % HostClockHz;
        for (long cycle = 0; cycle < driveCycles; cycle++)
        {
            _cpu.SetIrq(Via1.Irq || Via2.Irq);
            _cpu.Tick();
            Via1.Advance(1);
            Via2.Advance(1);
            DiskMechanics.AdvanceCycle();
            TotalDriveCycles++;
        }
    }

    public byte Read(uint address)
    {
        if (address < 0x1800) return _ram[address & (RamSize - 1)];
        if (address < 0x1C00) return Via1.Read(address & 0x0F);
        if (address < 0x2000) return Via2.Read(address & 0x0F);
        if (address >= 0xC000) return _rom[address - 0xC000];
        return 0xFF;
    }

    public void Write(uint address, byte value)
    {
        if (address is >= 0x1C00 and < 0x1C10) Via2RegisterWritten?.Invoke(address, value);
        if (address < 0x1800)
        {
            _ram[address & (RamSize - 1)] = value;
            return;
        }
        if (address < 0x1C00)
        {
            Via1.Write(address & 0x0F, value);
            return;
        }
        if (address < 0x2000) Via2.Write(address & 0x0F, value);
    }

    public void LoadD64(D64Image image, bool writeProtected = true)
    {
        ArgumentNullException.ThrowIfNull(image);
        var tracks = new Commodore1541Track?[84];
        for (var halfTrack = 0; halfTrack < tracks.Length; halfTrack++)
        {
            var diskTrack = halfTrack / 2 + 1;
            if (diskTrack <= image.Tracks)
                tracks[halfTrack] = Commodore1541TrackCodec.EncodeTrackForDrive(image, diskTrack);
        }
        DiskMechanics.LoadTracks(tracks, writeProtected);
    }

    public void LoadG64(Commodore1541G64Parser.DiskImage image, bool writeProtected = true)
    {
        ArgumentNullException.ThrowIfNull(image);
        DiskMechanics.LoadTracks(image.Tracks, writeProtected);
    }

    public void FlushD64(D64Image image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (DiskMechanics.IsWriteProtected) return;
        var decodedTracks = new Dictionary<int, byte[][]>();
        for (var slot = 0; slot < DiskMechanics.Tracks.Count; slot++)
        {
            var track = DiskMechanics.Tracks[slot];
            var physicalTrack = (slot / 2) + 1;
            if (track?.IsModified != true) continue;
            if (physicalTrack > image.Tracks)
                throw new InvalidDataException($"Modified track {physicalTrack} is outside the mounted D64 image.");

            var sectors = Commodore1541TrackCodec.DecodeTrackSectors(track.Data.Span, physicalTrack);
            if (decodedTracks.TryGetValue(physicalTrack, out var existing))
            {
                for (var sector = 0; sector < existing.Length; sector++)
                    if (!existing[sector].AsSpan().SequenceEqual(sectors[sector]))
                        throw new InvalidDataException($"Conflicting modified half-tracks for D64 track {physicalTrack}.");
            }
            else decodedTracks.Add(physicalTrack, sectors);
        }

        var patches = new Dictionary<(int Track, int Sector), byte[]>();
        foreach (var (track, sectors) in decodedTracks)
            for (var sector = 0; sector < sectors.Length; sector++)
                patches.Add((track, sector), sectors[sector]);
        image.PatchSectors(patches);
    }

    public void EjectDisk() => DiskMechanics.LoadTracks(Array.Empty<Commodore1541Track?>());
}
