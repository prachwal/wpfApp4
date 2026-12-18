using System.Buffers.Binary;
using System.IO;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Machines.ZxSpectrum;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

public sealed class ZxTrDosMediaTests
{
    [Fact]
    public void Trd_WritesAndReloadsSectors()
    {
        byte[] image = new byte[4096];
        image[0x8E3] = 0x16;
        ZxTrdImage disk = ZxTrdImage.Load(image, writable: true);
        byte[] sector = new byte[256];
        sector[0] = 0x42;
        disk.WriteSector(3, 1, 16, sector);
        Assert.True(disk.IsModified);
        Assert.Equal(0x42, ZxTrdImage.Load(disk.ToImage()).ReadSector(3, 1, 16).Span[0]);
        Assert.Throws<InvalidOperationException>(() => ZxTrdImage.Load(image).WriteSector(0, 0, 1, sector));
        Assert.Throws<ArgumentException>(() => disk.WriteSector(0, 0, 1, new byte[1]));
    }

    [Fact]
    public void Scl_ExpandsDirectoryAndData_AndChecksChecksum()
    {
        byte[] archive = new byte[9 + 14 + 256 + 4];
        "SINCLAIR"u8.CopyTo(archive);
        archive[8] = 1;
        "HELLO   B"u8.CopyTo(archive.AsSpan(9));
        archive[9 + 13] = 1;
        archive[23] = 0x42;
        uint sum = 0;
        foreach (byte value in archive.AsSpan(0, archive.Length - 4)) sum += value;
        BinaryPrimitives.WriteUInt32LittleEndian(archive.AsSpan(archive.Length - 4), sum);
        ZxTrdImage disk = ZxSclImage.Load(archive);
        Assert.False(disk.IsWritable);
        Assert.Equal(1, disk.ReadSector(0, 0, 1).Span[15]);
        Assert.Equal(0x42, disk.ReadSector(0, 1, 1).Span[0]);
        archive[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => ZxSclImage.Load(archive));
    }

    [Fact]
    public void Scl_SavesChangedFilesAndOmitsDeletedEntries()
    {
        byte[] archive = new byte[9 + 28 + 512];
        "SINCLAIR"u8.CopyTo(archive);
        archive[8] = 2;
        "FIRST   B"u8.CopyTo(archive.AsSpan(9));
        "SECOND  C"u8.CopyTo(archive.AsSpan(23));
        archive[22] = archive[36] = 1;
        archive[37] = 0x42;
        ZxTrdImage disk = ZxSclImage.Load(archive, writable: true);
        byte[] sector = disk.ReadSector(0, 0, 1).ToArray();
        sector[16] = 1;
        disk.WriteSector(0, 0, 1, sector);
        sector = disk.ReadSector(0, 1, 1).ToArray();
        sector[0] = 0x99;
        disk.WriteSector(0, 1, 1, sector);

        byte[] saved = ZxSclImage.Save(disk);
        Assert.Equal(1, saved[8]);
        Assert.Equal(9 + 14 + 256 + 4, saved.Length);
        ZxTrdImage reopened = ZxSclImage.Load(saved);
        Assert.Equal((byte)'F', reopened.ReadSector(0, 0, 1).Span[0]);
        Assert.Equal(0x99, reopened.ReadSector(0, 1, 1).Span[0]);

        sector = disk.ReadSector(0, 0, 1).ToArray();
        sector[14] = 16;
        disk.WriteSector(0, 0, 1, sector);
        Assert.Throws<InvalidDataException>(() => ZxSclImage.Save(disk));
    }

    [Fact]
    public void NativeState_RestoresMicrodriveMidTransferAndCartridgeFlags()
    {
        ZxSpectrumModel model = ZxSpectrumModel.FindById("zx48")!;
        ZxUla ula = new(model.FrameTStates);
        ZxBus bus = new(model, new ZxMemory(model, new byte[model.RomSizeBytes]), ula, new ZxKeyboard(ula), new ZxTapeDeck());
        CpuZ80 cpu = new(bus, bus);
        ZxInterface1 device = new(new byte[ZxInterface1.RomLength]);
        bus.Interface1 = device;
        ZxMdrCartridge cartridge = ZxMdrCartridge.Parse(new byte[10 * ZxMdrCartridge.SectorLength]);
        cartridge.Data[3] = 0x42;
        cartridge.IsWriteProtected = true;
        device.Insert(0, cartridge);
        device.TryWrite(0xEF, 0xEE);
        device.TryWrite(0xEF, 0xEC);
        for (int i = 0; i < 3; i++) device.TryRead(0xE7, out _);
        device.BeforeOpcodeFetch(0x0008);

        ZxSaveState saved = ZxSaveState.Deserialize(ZxSaveState.Capture(bus, cpu).Serialize());
        device.TryRead(0xE7, out byte expected);
        Assert.Equal(0x42, expected);
        cartridge.Data[3] = 0;
        device.Reset();
        saved.Restore(bus, cpu);
        Assert.True(device.IsRomPaged);
        Assert.True(device.GetCartridge(0)!.IsWriteProtected);
        Assert.True(device.GetCartridge(0)!.IsModified);
        Assert.Equal([1], device.RunningDrives);
        Assert.True(device.TryRead(0xE7, out byte actual));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Interface1_RoundTripsPagedRomAndMicrodriveHead()
    {
        ZxSpectrumModel model = ZxSpectrumModel.FindById("zx48")!;
        ZxUla ula = new(model.FrameTStates);
        ZxBus bus = new(model, new ZxMemory(model, new byte[model.RomSizeBytes]), ula, new ZxKeyboard(ula), new ZxTapeDeck());
        ZxInterface1 device = new(new byte[ZxInterface1.RomLength]);
        bus.Interface1 = device;
        device.Insert(0, ZxMdrCartridge.CreateBlank(10));
        device.TryWrite(0xEF, 0xEE);
        device.TryWrite(0xEF, 0xEC);
        device.TryRead(0xE7, out _);
        device.BeforeOpcodeFetch(0x0008);
        ZxInterface1State saved = device.CaptureState();
        device.Reset();
        device.RestoreState(saved);
        ZxInterface1State restored = device.CaptureState();
        Assert.True(device.IsRomPaged);
        Assert.True(restored.Drives[0].MotorOn);
        Assert.Equal(saved.Drives[0].Head, restored.Drives[0].Head);
        Assert.Equal(saved.Drives[0].Transferred, restored.Drives[0].Transferred);
        Assert.Equal(saved.Drives[0].Cartridge!.Data, restored.Drives[0].Cartridge!.Data);
        Assert.Equal(0, bus.Memory.Read(0));
    }
}
