using System.Text;
using Xunit;
using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// What a DOS would do to the disk, in the test: a small FAT16 driver over <see cref="IHardDiskImage"/> sector reads and writes
/// (create, overwrite, delete, mkdir, rename). It writes the FAT and the directories the way a guest does, sector by sector.
/// </summary>
internal sealed class GuestFat
{
    private readonly IHardDiskImage _image;
    private readonly long _partition;
    private readonly int _spc;
    private readonly int _fatSectors;
    private readonly long _fatStart;
    private readonly long _rootStart;
    private readonly long _dataStart;
    private readonly int _rootSectors;
    private readonly byte[] _fat;
    private readonly int _maxCluster;

    public GuestFat(IHardDiskImage image)
    {
        _image = image;
        byte[] mbr = Read(0);
        _partition = BitConverter.ToUInt32(mbr, 0x1BE + 8);
        byte[] boot = Read(_partition);
        _spc = boot[13];
        _fatSectors = BitConverter.ToUInt16(boot, 22);
        _fatStart = _partition + BitConverter.ToUInt16(boot, 14);
        _rootSectors = BitConverter.ToUInt16(boot, 17) * 32 / 512;
        _rootStart = _fatStart + (2L * _fatSectors);
        _dataStart = _rootStart + _rootSectors;
        _fat = new byte[_fatSectors * 512];
        for (int i = 0; i < _fatSectors; i++)
        {
            Read(_fatStart + i).CopyTo(_fat, i * 512);
        }

        _maxCluster = (int)((image.TotalSectors - _dataStart) / _spc) + 1;
    }

    public int FreeClusters => Enumerable.Range(2, _maxCluster - 1).Count(c => Fat(c) == 0);

    private byte[] Read(long lba)
    {
        byte[] buffer = new byte[512];
        _image.ReadSector(lba, buffer);
        return buffer;
    }

    private int Fat(int cluster) => BitConverter.ToUInt16(_fat, cluster * 2);

    private void SetFat(int cluster, int value)
    {
        _fat[cluster * 2] = (byte)value;
        _fat[(cluster * 2) + 1] = (byte)(value >> 8);
    }

    private void WriteFat()
    {
        for (int i = 0; i < _fatSectors; i++)
        {
            _image.WriteSector(_fatStart + i, _fat.AsSpan(i * 512, 512));
            _image.WriteSector(_fatStart + _fatSectors + i, _fat.AsSpan(i * 512, 512));
        }
    }

    private long ClusterLba(int cluster) => _dataStart + ((long)(cluster - 2) * _spc);

    private List<int> Chain(int first)
    {
        List<int> chain = [];
        for (int c = first; c >= 2 && c <= _maxCluster && chain.Count <= _maxCluster; c = Fat(c))
        {
            chain.Add(c);
            if (Fat(c) >= 0xFFF8)
            {
                break;
            }
        }

        return chain;
    }

    /// <summary>Takes <paramref name="count"/> free clusters as one chain; -1 when the disk is full.</summary>
    private int Allocate(int count)
    {
        List<int> taken = [];
        for (int c = 2; c <= _maxCluster && taken.Count < count; c++)
        {
            if (Fat(c) == 0)
            {
                taken.Add(c);
            }
        }

        if (taken.Count < count)
        {
            return -1;
        }

        for (int i = 0; i < taken.Count; i++)
        {
            SetFat(taken[i], i == taken.Count - 1 ? 0xFFFF : taken[i + 1]);
        }

        return taken[0];
    }

    private void Free(int first)
    {
        foreach (int c in Chain(first))
        {
            SetFat(c, 0);
        }
    }

    private byte[] ReadArea(int dirCluster)
    {
        if (dirCluster == 0)
        {
            byte[] root = new byte[_rootSectors * 512];
            for (int i = 0; i < _rootSectors; i++)
            {
                Read(_rootStart + i).CopyTo(root, i * 512);
            }

            return root;
        }

        List<int> chain = Chain(dirCluster);
        byte[] area = new byte[chain.Count * _spc * 512];
        for (int c = 0; c < chain.Count; c++)
        {
            for (int s = 0; s < _spc; s++)
            {
                Read(ClusterLba(chain[c]) + s).CopyTo(area, ((c * _spc) + s) * 512);
            }
        }

        return area;
    }

    private void WriteArea(int dirCluster, byte[] area)
    {
        if (dirCluster == 0)
        {
            for (int i = 0; i < _rootSectors; i++)
            {
                _image.WriteSector(_rootStart + i, area.AsSpan(i * 512, 512));
            }

            return;
        }

        List<int> chain = Chain(dirCluster);
        for (int c = 0; c < chain.Count; c++)
        {
            for (int s = 0; s < _spc; s++)
            {
                _image.WriteSector(ClusterLba(chain[c]) + s, area.AsSpan(((c * _spc) + s) * 512, 512));
            }
        }
    }

    private static byte[] Name11(string name)
    {
        string[] parts = name.Split('.');
        string text = parts[0].PadRight(8) + (parts.Length > 1 ? parts[1] : string.Empty).PadRight(3);
        return Encoding.ASCII.GetBytes(text);
    }

    private (int Cluster, int Offset)? Find(string path, out int parent)
    {
        string[] parts = path.Split('/');
        parent = 0;
        int dir = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            byte[] area = ReadArea(dir);
            byte[] want = Name11(parts[i]);
            int found = -1;
            for (int o = 0; o + 32 <= area.Length && area[o] != 0; o += 32)
            {
                if (area[o] != 0xE5 && area.AsSpan(o, 11).SequenceEqual(want))
                {
                    found = o;
                    break;
                }
            }

            if (found < 0)
            {
                return null;
            }

            int cluster = BitConverter.ToUInt16(area, found + 26);
            if (i == parts.Length - 1)
            {
                parent = dir;
                return (cluster, found);
            }

            dir = cluster;
        }

        return null;
    }

    private int DirOf(string path)
    {
        int slash = path.LastIndexOf('/');
        if (slash < 0)
        {
            return 0;
        }

        return Find(path[..slash], out _) is { } found ? found.Cluster : throw new InvalidOperationException("no such folder " + path);
    }

    private void AddEntry(int dir, string name, byte attributes, int first, int size)
    {
        byte[] area = ReadArea(dir);
        int slot = -1;
        for (int o = 0; o + 32 <= area.Length; o += 32)
        {
            if (area[o] == 0 || area[o] == 0xE5)
            {
                slot = o;
                break;
            }
        }

        if (slot < 0)
        {
            if (dir == 0)
            {
                throw new InvalidOperationException("root is full");
            }

            int extra = Allocate(1);
            Assert.NotEqual(-1, extra);
            int last = Chain(dir).Last();
            SetFat(last, extra);
            for (int s = 0; s < _spc; s++)
            {
                _image.WriteSector(ClusterLba(extra) + s, new byte[512]);
            }

            area = ReadArea(dir);
            slot = area.Length - (_spc * 512);
        }

        Array.Clear(area, slot, 32);
        Name11(name).CopyTo(area, slot);
        area[slot + 11] = attributes;
        BitConverter.TryWriteBytes(area.AsSpan(slot + 26, 2), (ushort)first);
        BitConverter.TryWriteBytes(area.AsSpan(slot + 28, 4), (uint)size);
        WriteArea(dir, area);
    }

    /// <summary>Creates the file (or fails with false when the disk is full).</summary>
    public bool Create(string path, byte[] data)
    {
        int dir = DirOf(path);
        string name = path[(path.LastIndexOf('/') + 1)..];
        int first = 0;
        if (data.Length > 0)
        {
            int clusters = (data.Length + (_spc * 512) - 1) / (_spc * 512);
            first = Allocate(clusters);
            if (first < 0)
            {
                return false;
            }

            List<int> chain = Chain(first);
            for (int c = 0; c < chain.Count; c++)
            {
                for (int s = 0; s < _spc; s++)
                {
                    byte[] sector = new byte[512];
                    int offset = ((c * _spc) + s) * 512;
                    if (offset < data.Length)
                    {
                        Array.Copy(data, offset, sector, 0, Math.Min(512, data.Length - offset));
                    }

                    _image.WriteSector(ClusterLba(chain[c]) + s, sector);
                }
            }
        }

        AddEntry(dir, name, 0x20, first, data.Length);
        WriteFat();
        return true;
    }

    public void Mkdir(string path)
    {
        int dir = DirOf(path);
        int cluster = Allocate(1);
        Assert.NotEqual(-1, cluster);
        for (int s = 0; s < _spc; s++)
        {
            _image.WriteSector(ClusterLba(cluster) + s, new byte[512]);
        }

        WriteFat();
        AddEntry(dir, path[(path.LastIndexOf('/') + 1)..], 0x10, cluster, 0);
        byte[] area = ReadArea(cluster);
        Array.Fill(area, (byte)0x20, 0, 22);
        area[0] = (byte)'.';
        area[11] = 0x10;
        BitConverter.TryWriteBytes(area.AsSpan(26, 2), (ushort)cluster);
        area[32] = area[33] = (byte)'.';
        area[43] = 0x10;
        BitConverter.TryWriteBytes(area.AsSpan(58, 2), (ushort)dir);
        WriteArea(cluster, area);
    }

    public void Delete(string path)
    {
        (int cluster, int offset) = Find(path, out int parent) ?? throw new InvalidOperationException("no such entry " + path);
        byte[] area = ReadArea(parent);
        if ((area[offset + 11] & 0x10) != 0)
        {
            byte[] inside = ReadArea(cluster);
            for (int o = 64; o + 32 <= inside.Length && inside[o] != 0; o += 32)
            {
                if (inside[o] != 0xE5)
                {
                    string child = Encoding.ASCII.GetString(inside, o, 8).TrimEnd() + (Encoding.ASCII.GetString(inside, o + 8, 3).TrimEnd() is { Length: > 0 } ext ? "." + ext : string.Empty);
                    Delete(path + "/" + child);
                }
            }
        }

        if (cluster >= 2)
        {
            Free(cluster);
        }

        area = ReadArea(parent);
        area[offset] = 0xE5;
        WriteArea(parent, area);
        WriteFat();
    }

    public void Rename(string path, string newName)
    {
        (_, int offset) = Find(path, out int parent) ?? throw new InvalidOperationException("no such entry " + path);
        byte[] area = ReadArea(parent);
        Name11(newName).CopyTo(area, offset);
        WriteArea(parent, area);
    }
}
