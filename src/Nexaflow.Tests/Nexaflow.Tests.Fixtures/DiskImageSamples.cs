using System.Buffers.Binary;
using System.Text;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// One valid image of every disk kind the file map opens, each holding something to browse to. The disks are one 1.44 MB FAT12 floppy
/// — a volume label and <c>README.TXT</c> — as a raw image and in each container: a fixed VHD, a dynamic VHDX, a monolithic sparse
/// VMDK carrying its own descriptor, a dynamic VDI and a UDIF DMG. The disc is an ISO 9660 volume holding the same file. Written here
/// byte by byte from each format's specification — not by the library the viewer reads them with — so reading one back tests the
/// reader against the format, not against itself.
/// </summary>
public sealed class DiskImageSamples : ISampleSet
{
    /// <summary>What every image holds, as <c>README.TXT</c>.</summary>
    public const string Readme = "A file on a disk image.\r\n";

    private const int Sector = 512;
    private const int FloppySectors = 2880;
    private static readonly DateTime Epoch = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid DiskId = new("6d0f8d4e-5a1b-4a7c-9a39-2f6a4c8e1b01");

    public string SubDirectory => "disk-formats";

    public IReadOnlyList<SampleFile> Files { get; } = Build();

    private static IReadOnlyList<SampleFile> Build()
    {
        var floppy = Floppy();
        return
        [
            SampleFile.Raw("floppy.img", floppy),
            SampleFile.Raw("floppy.vhd", FixedVhd(floppy)),
            SampleFile.Raw("floppy.vhdx", DynamicVhdx(floppy)),
            SampleFile.Raw("floppy.vmdk", SparseVmdk(floppy)),
            SampleFile.Raw("floppy.vdi", DynamicVdi(floppy)),
            SampleFile.Raw("floppy.dmg", RawDmg(floppy)),
            SampleFile.Raw("disc.iso", Iso9660()),
        ];
    }

    // ── The floppy ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A 1.44 MB FAT12 floppy: the boot sector's BIOS parameter block, two copies of the FAT (cluster 2 the file's only one), the root
    /// directory holding the volume label and <c>README.TXT</c>, and the file in the first data cluster.
    /// </summary>
    private static byte[] Floppy()
    {
        var disk = new byte[FloppySectors * Sector];
        var boot = disk.AsSpan(0, Sector);
        boot[0] = 0xEB; boot[1] = 0x3C; boot[2] = 0x90;
        Encoding.ASCII.GetBytes("NEXAFLOW", boot[3..]);
        BinaryPrimitives.WriteUInt16LittleEndian(boot[11..], Sector);
        boot[13] = 1;                                                    // sectors per cluster
        BinaryPrimitives.WriteUInt16LittleEndian(boot[14..], 1);        // reserved sectors
        boot[16] = 2;                                                    // FATs
        BinaryPrimitives.WriteUInt16LittleEndian(boot[17..], 224);      // root entries
        BinaryPrimitives.WriteUInt16LittleEndian(boot[19..], FloppySectors);
        boot[21] = 0xF0;                                                 // media: 3.5" high density
        BinaryPrimitives.WriteUInt16LittleEndian(boot[22..], 9);        // sectors per FAT
        BinaryPrimitives.WriteUInt16LittleEndian(boot[24..], 18);       // sectors per track
        BinaryPrimitives.WriteUInt16LittleEndian(boot[26..], 2);        // heads
        boot[38] = 0x29;                                                 // extended boot signature
        BinaryPrimitives.WriteUInt32LittleEndian(boot[39..], 0x4E584631);
        Encoding.ASCII.GetBytes("NEXAFLOW   FAT12   ", boot[43..]);
        boot[510] = 0x55; boot[511] = 0xAA;

        // Entries 0 and 1 hold the media byte; entry 2, the file's one cluster, ends its chain.
        byte[] fat = [0xF0, 0xFF, 0xFF, 0xFF, 0x0F, 0x00];
        fat.CopyTo(disk, 1 * Sector);
        fat.CopyTo(disk, 10 * Sector);

        var root = disk.AsSpan(19 * Sector, 14 * Sector);
        Encoding.ASCII.GetBytes("NEXAFLOW   ", root);
        root[11] = 0x08;                                                 // volume label
        var file = root[32..];
        Encoding.ASCII.GetBytes("README  TXT", file);
        file[11] = 0x20;                                                 // archive
        var (date, time) = FatStamp(Epoch);
        BinaryPrimitives.WriteUInt16LittleEndian(file[14..], time);
        BinaryPrimitives.WriteUInt16LittleEndian(file[16..], date);
        BinaryPrimitives.WriteUInt16LittleEndian(file[18..], date);
        BinaryPrimitives.WriteUInt16LittleEndian(file[22..], time);
        BinaryPrimitives.WriteUInt16LittleEndian(file[24..], date);
        BinaryPrimitives.WriteUInt16LittleEndian(file[26..], 2);        // first cluster
        BinaryPrimitives.WriteUInt32LittleEndian(file[28..], (uint)Readme.Length);

        Encoding.ASCII.GetBytes(Readme, disk.AsSpan(33 * Sector));     // cluster 2: past boot, FATs and root directory
        return disk;
    }

    private static (ushort Date, ushort Time) FatStamp(DateTime at) =>
        ((ushort)(((at.Year - 1980) << 9) | (at.Month << 5) | at.Day), (ushort)((at.Hour << 11) | (at.Minute << 5) | (at.Second / 2)));

    // ── VHD ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>A fixed VHD: the disk as it is, then the 512-byte footer saying so, its checksum the complement of its bytes' sum.</summary>
    private static byte[] FixedVhd(byte[] disk)
    {
        var vhd = new byte[disk.Length + Sector];
        disk.CopyTo(vhd, 0);
        var footer = vhd.AsSpan(disk.Length);
        Encoding.ASCII.GetBytes("conectix", footer);
        BinaryPrimitives.WriteUInt32BigEndian(footer[8..], 2);           // features: reserved bit
        BinaryPrimitives.WriteUInt32BigEndian(footer[12..], 0x00010000); // format version
        BinaryPrimitives.WriteUInt64BigEndian(footer[16..], ulong.MaxValue); // no dynamic header
        BinaryPrimitives.WriteUInt32BigEndian(footer[24..], (uint)(Epoch - new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
        Encoding.ASCII.GetBytes("nxfl", footer[28..]);
        BinaryPrimitives.WriteUInt32BigEndian(footer[32..], 0x00010000);
        Encoding.ASCII.GetBytes("Wi2k", footer[36..]);
        BinaryPrimitives.WriteUInt64BigEndian(footer[40..], (ulong)disk.Length);
        BinaryPrimitives.WriteUInt64BigEndian(footer[48..], (ulong)disk.Length);
        BinaryPrimitives.WriteUInt16BigEndian(footer[56..], 80);         // cylinders
        footer[58] = 2;                                                  // heads
        footer[59] = 18;                                                 // sectors per track
        BinaryPrimitives.WriteUInt32BigEndian(footer[60..], 2);          // fixed
        DiskId.ToByteArray().CopyTo(footer[68..]);
        uint sum = 0;
        foreach (var b in footer) sum += b;
        BinaryPrimitives.WriteUInt32BigEndian(footer[64..], ~sum);
        return vhd;
    }

    // ── VHDX ─────────────────────────────────────────────────────────────────────────────────

    private const int Mb = 1 << 20;

    /// <summary>
    /// A dynamic VHDX with 1 MB blocks: the file identifier, two headers and two region tables (each CRC-32C checked), an empty log,
    /// the metadata region (block size, disk size, sector sizes, disk id), the block allocation table, and every block of the disk
    /// that holds anything, marked fully present.
    /// </summary>
    private static byte[] DynamicVhdx(byte[] disk)
    {
        var blocks = (disk.Length + Mb - 1) / Mb;
        var used = Enumerable.Range(0, blocks).Where(b => disk.AsSpan(b * Mb, Math.Min(Mb, disk.Length - (b * Mb))).ContainsAnyExcept((byte)0)).ToList();
        const long log = 1 * Mb, metadata = 2 * Mb, bat = 3 * Mb, payload = 4 * Mb;
        var vhdx = new byte[payload + (used.Count * Mb)];

        Encoding.ASCII.GetBytes("vhdxfile", vhdx);
        Encoding.Unicode.GetBytes("Nexaflow", vhdx.AsSpan(8));

        for (var copy = 0; copy < 2; copy++)
        {
            var header = vhdx.AsSpan(((1 + copy) * 64 * 1024), 4096);
            Encoding.ASCII.GetBytes("head", header);
            BinaryPrimitives.WriteUInt64LittleEndian(header[8..], (ulong)(1 + copy));   // sequence: the second is current
            new Guid("1f1d8d3c-0d7e-4a4f-8b38-5c0b8a6d7e21").ToByteArray().CopyTo(header[16..]);   // file write
            new Guid("2a2e9e4d-1e8f-4b5a-9c49-6d1c9b7e8f32").ToByteArray().CopyTo(header[32..]);   // data write
            BinaryPrimitives.WriteUInt16LittleEndian(header[66..], 1);                   // version
            BinaryPrimitives.WriteUInt32LittleEndian(header[68..], Mb);                  // log length
            BinaryPrimitives.WriteUInt64LittleEndian(header[72..], log);
            BinaryPrimitives.WriteUInt32LittleEndian(header[4..], Crc32C(header));

            var regions = vhdx.AsSpan((3 + copy) * 64 * 1024, 64 * 1024);
            Encoding.ASCII.GetBytes("regi", regions);
            BinaryPrimitives.WriteUInt32LittleEndian(regions[8..], 2);
            Region(regions[16..], "2dc27766-f623-4200-9d64-115e9bfd4a08", bat);          // the block allocation table
            Region(regions[48..], "8b7ca206-4790-4b9a-b8fe-575f050f886e", metadata);
            BinaryPrimitives.WriteUInt32LittleEndian(regions[4..], Crc32C(regions));
        }

        var meta = vhdx.AsSpan((int)metadata, Mb);
        Encoding.ASCII.GetBytes("metadata", meta);
        BinaryPrimitives.WriteUInt16LittleEndian(meta[10..], 5);
        var item = 64 * 1024;
        Item(0, "caa16737-fa36-4d43-b3b6-33f0aa44e76b", 8, required: true, virtualDisk: false, value =>
            BinaryPrimitives.WriteUInt32LittleEndian(value, Mb));                              // file parameters: block size, no parent
        Item(1, "2fa54224-cd1b-4876-b211-5dbed83bf4b8", 8, true, true, value =>
            BinaryPrimitives.WriteUInt64LittleEndian(value, (ulong)disk.Length));
        Item(2, "beca12ab-b2e6-4523-93ef-c309e000c746", 16, true, true, value => DiskId.ToByteArray().CopyTo(value));
        Item(3, "8141bf1d-a96f-4709-ba47-f233a8faab5f", 4, true, true, value =>
            BinaryPrimitives.WriteUInt32LittleEndian(value, Sector));                         // logical sector size
        Item(4, "cda348c7-445d-4471-9cc9-e9885251c556", 4, true, true, value =>
            BinaryPrimitives.WriteUInt32LittleEndian(value, Sector));                         // physical sector size

        for (var i = 0; i < used.Count; i++)
        {
            var at = payload + (i * Mb);
            // State 6, fully present; the offset in MB above bit 20.
            BinaryPrimitives.WriteUInt64LittleEndian(vhdx.AsSpan((int)bat + (used[i] * 8)), 6UL | ((ulong)(at / Mb) << 20));
            disk.AsSpan(used[i] * Mb, Math.Min(Mb, disk.Length - (used[i] * Mb))).CopyTo(vhdx.AsSpan((int)at));
        }
        return vhdx;

        static void Region(Span<byte> entry, string guid, long offset)
        {
            new Guid(guid).ToByteArray().CopyTo(entry);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], (ulong)offset);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[24..], Mb);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[28..], 1);   // required
        }

        void Item(int index, string guid, int length, bool required, bool virtualDisk, Action<Span<byte>> write)
        {
            var entry = vhdx.AsSpan((int)metadata + 32 + (index * 32), 32);
            new Guid(guid).ToByteArray().CopyTo(entry);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[16..], (uint)item);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[20..], (uint)length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[24..], (virtualDisk ? 2u : 0u) | (required ? 4u : 0u));
            write(vhdx.AsSpan((int)metadata + item, length));
            item += 8 * ((length + 7) / 8);
        }
    }

    /// <summary>CRC-32C (Castagnoli), as VHDX checks its headers and region tables: over the structure with its checksum field zero.</summary>
    private static uint Crc32C(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0x82F63B78u ^ (crc >> 1) : crc >> 1;
        }
        return crc ^ 0xFFFFFFFFu;
    }

    // ── VMDK ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A monolithic sparse VMDK: the KDMV header, the descriptor embedded after it, redundant and primary grain directories each
    /// naming one grain table, and the grains of the disk that hold anything — 64 KB each, the rest of the disk unallocated.
    /// </summary>
    private static byte[] SparseVmdk(byte[] disk)
    {
        const int grain = 128;                                  // sectors
        var capacity = disk.Length / Sector;
        var grains = (capacity + grain - 1) / grain;
        const int descriptorAt = 1, descriptorSectors = 20, rgdAt = 21, rgtAt = 22, gdAt = 26, gtAt = 27, overhead = 128;

        var used = Enumerable.Range(0, grains).Where(g => disk.AsSpan(g * grain * Sector, Math.Min(grain * Sector, disk.Length - (g * grain * Sector))).ContainsAnyExcept((byte)0)).ToList();
        var vmdk = new byte[(overhead + (used.Count * grain)) * Sector];

        var header = vmdk.AsSpan(0, Sector);
        Encoding.ASCII.GetBytes("KDMV", header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 1);                 // version
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], 3);                 // flags: valid newline test, redundant grain table
        BinaryPrimitives.WriteUInt64LittleEndian(header[12..], (ulong)capacity);
        BinaryPrimitives.WriteUInt64LittleEndian(header[20..], grain);
        BinaryPrimitives.WriteUInt64LittleEndian(header[28..], descriptorAt);
        BinaryPrimitives.WriteUInt64LittleEndian(header[36..], descriptorSectors);
        BinaryPrimitives.WriteUInt32LittleEndian(header[44..], 512);              // entries per grain table
        BinaryPrimitives.WriteUInt64LittleEndian(header[48..], rgdAt);
        BinaryPrimitives.WriteUInt64LittleEndian(header[56..], gdAt);
        BinaryPrimitives.WriteUInt64LittleEndian(header[64..], overhead);
        header[73] = (byte)'\n'; header[74] = (byte)' '; header[75] = (byte)'\r'; header[76] = (byte)'\n';

        var descriptor =
            "# Disk DescriptorFile\nversion=1\nCID=fffffffe\nparentCID=ffffffff\ncreateType=\"monolithicSparse\"\n\n" +
            $"# Extent description\nRW {capacity} SPARSE \"floppy.vmdk\"\n\n" +
            "# The Disk Data Base\n#DDB\n\nddb.virtualHWVersion = \"4\"\nddb.geometry.cylinders = \"80\"\nddb.geometry.heads = \"2\"\n" +
            "ddb.geometry.sectors = \"18\"\nddb.adapterType = \"ide\"\n";
        Encoding.ASCII.GetBytes(descriptor, vmdk.AsSpan(descriptorAt * Sector));

        BinaryPrimitives.WriteUInt32LittleEndian(vmdk.AsSpan(rgdAt * Sector), rgtAt);
        BinaryPrimitives.WriteUInt32LittleEndian(vmdk.AsSpan(gdAt * Sector), gtAt);
        for (var i = 0; i < used.Count; i++)
        {
            var at = overhead + (i * grain);
            BinaryPrimitives.WriteUInt32LittleEndian(vmdk.AsSpan((rgtAt * Sector) + (used[i] * 4)), (uint)at);
            BinaryPrimitives.WriteUInt32LittleEndian(vmdk.AsSpan((gtAt * Sector) + (used[i] * 4)), (uint)at);
            disk.AsSpan(used[i] * grain * Sector, Math.Min(grain * Sector, disk.Length - (used[i] * grain * Sector))).CopyTo(vmdk.AsSpan(at * Sector));
        }
        return vmdk;
    }

    // ── VDI ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>A dynamic VDI with 1 MB blocks: VirtualBox's pre-header and header, the block map, and the blocks that hold anything.</summary>
    private static byte[] DynamicVdi(byte[] disk)
    {
        var blocks = (disk.Length + Mb - 1) / Mb;
        var used = Enumerable.Range(0, blocks).Where(b => disk.AsSpan(b * Mb, Math.Min(Mb, disk.Length - (b * Mb))).ContainsAnyExcept((byte)0)).ToList();
        const int map = 0x200, data = 0x1000;
        var vdi = new byte[data + (used.Count * Mb)];

        Encoding.ASCII.GetBytes("<<< Oracle VM VirtualBox Disk Image >>>\n", vdi);
        BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(0x40), 0xBEDA107F);
        BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(0x44), 0x00010001);   // version 1.1
        BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(0x48), 0x190);        // header size
        BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(0x4C), 1);            // dynamic
        BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(0x154), map);
        BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(0x158), data);
        BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(0x168), Sector);      // legacy geometry: sector size
        BinaryPrimitives.WriteUInt64LittleEndian(vdi.AsSpan(0x170), (ulong)disk.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(0x178), Mb);
        BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(0x180), (uint)blocks);
        BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(0x184), (uint)used.Count);
        DiskId.ToByteArray().CopyTo(vdi, 0x188);                                   // created
        DiskId.ToByteArray().CopyTo(vdi, 0x198);                                   // last modified

        for (var b = 0; b < blocks; b++)
            BinaryPrimitives.WriteUInt32LittleEndian(vdi.AsSpan(map + (b * 4)), used.IndexOf(b) is var at and >= 0 ? (uint)at : uint.MaxValue);
        for (var i = 0; i < used.Count; i++)
            disk.AsSpan(used[i] * Mb, Math.Min(Mb, disk.Length - (used[i] * Mb))).CopyTo(vdi.AsSpan(data + (i * Mb)));
        return vdi;
    }

    // ── DMG ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A UDIF disk image: the disk as its data fork, the property list whose one block table (mish) maps all of it as raw sectors,
    /// and the 512-byte koly trailer pointing at both.
    /// </summary>
    private static byte[] RawDmg(byte[] disk)
    {
        var sectors = (ulong)(disk.Length / Sector);
        var mish = new byte[204 + (2 * 40)];
        Encoding.ASCII.GetBytes("mish", mish);
        BinaryPrimitives.WriteUInt32BigEndian(mish.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt64BigEndian(mish.AsSpan(16), sectors);
        BinaryPrimitives.WriteUInt32BigEndian(mish.AsSpan(200), 2);           // chunks
        Chunk(204, 0x00000001, 0, sectors, 0, (ulong)disk.Length);           // raw
        Chunk(244, 0xFFFFFFFF, sectors, 0, (ulong)disk.Length, 0);           // the end
        var plist =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
            "<plist version=\"1.0\">\n<dict>\n\t<key>resource-fork</key>\n\t<dict>\n\t\t<key>blkx</key>\n\t\t<array>\n\t\t\t<dict>\n" +
            "\t\t\t\t<key>Attributes</key>\n\t\t\t\t<string>0x0050</string>\n\t\t\t\t<key>CFName</key>\n\t\t\t\t<string>whole disk (DOS_FAT_12 : 0)</string>\n" +
            $"\t\t\t\t<key>Data</key>\n\t\t\t\t<data>{Convert.ToBase64String(mish)}</data>\n\t\t\t\t<key>ID</key>\n\t\t\t\t<string>0</string>\n" +
            "\t\t\t\t<key>Name</key>\n\t\t\t\t<string>whole disk (DOS_FAT_12 : 0)</string>\n\t\t\t</dict>\n\t\t</array>\n\t</dict>\n</dict>\n</plist>\n";
        var xml = Encoding.UTF8.GetBytes(plist);

        var dmg = new byte[disk.Length + xml.Length + Sector];
        disk.CopyTo(dmg, 0);
        xml.CopyTo(dmg, disk.Length);
        var koly = dmg.AsSpan(disk.Length + xml.Length);
        Encoding.ASCII.GetBytes("koly", koly);
        BinaryPrimitives.WriteUInt32BigEndian(koly[4..], 4);                 // version
        BinaryPrimitives.WriteUInt32BigEndian(koly[8..], Sector);            // header size
        BinaryPrimitives.WriteUInt32BigEndian(koly[12..], 1);                // flattened
        BinaryPrimitives.WriteUInt64BigEndian(koly[32..], (ulong)disk.Length);   // data fork: from 0
        BinaryPrimitives.WriteUInt32BigEndian(koly[56..], 1);                // segment 1
        BinaryPrimitives.WriteUInt32BigEndian(koly[60..], 1);                // of 1
        DiskId.ToByteArray().CopyTo(koly[64..]);
        BinaryPrimitives.WriteUInt64BigEndian(koly[216..], (ulong)disk.Length);  // the property list's offset
        BinaryPrimitives.WriteUInt64BigEndian(koly[224..], (ulong)xml.Length);
        BinaryPrimitives.WriteUInt32BigEndian(koly[488..], 1);               // image variant: device image
        BinaryPrimitives.WriteUInt64BigEndian(koly[492..], sectors);
        return dmg;

        void Chunk(int at, uint type, ulong first, ulong count, ulong offset, ulong length)
        {
            BinaryPrimitives.WriteUInt32BigEndian(mish.AsSpan(at), type);
            BinaryPrimitives.WriteUInt64BigEndian(mish.AsSpan(at + 8), first);
            BinaryPrimitives.WriteUInt64BigEndian(mish.AsSpan(at + 16), count);
            BinaryPrimitives.WriteUInt64BigEndian(mish.AsSpan(at + 24), offset);
            BinaryPrimitives.WriteUInt64BigEndian(mish.AsSpan(at + 32), length);
        }
    }

    // ── ISO 9660 ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// An ISO 9660 disc of 2 KB sectors: the empty system area, the primary volume descriptor and the set's terminator, the path table
    /// in both byte orders, the root directory (itself, its parent, and the file), and the file.
    /// </summary>
    private static byte[] Iso9660()
    {
        const int block = 2048, pvd = 16, terminator = 17, pathL = 18, pathM = 19, rootAt = 20, fileAt = 21, blocks = 22;
        var iso = new byte[blocks * block];
        var root = Directory(rootAt, fileAt);

        var v = iso.AsSpan(pvd * block, block);
        v[0] = 1;
        Encoding.ASCII.GetBytes("CD001", v[1..]);
        v[6] = 1;
        Padded(v[8..], 32, "NEXAFLOW");
        Padded(v[40..], 32, "NEXAFLOW_SAMPLE");
        Both32(v[80..], blocks);
        Both16(v[120..], 1);                                // volume set size
        Both16(v[124..], 1);                                // sequence number
        Both16(v[128..], block);
        Both32(v[132..], 10);                               // path table size
        BinaryPrimitives.WriteUInt32LittleEndian(v[140..], pathL);
        BinaryPrimitives.WriteUInt32BigEndian(v[148..], pathM);
        Record(v[156..], rootAt, root.Length, directory: true, name: [0]);
        foreach (var (at, size) in new[] { (190, 128), (318, 128), (446, 128), (574, 128), (702, 37), (739, 37), (776, 37) }) Padded(v[at..], size, "");
        Encoding.ASCII.GetBytes("2020010100000000", v[813..]);
        Encoding.ASCII.GetBytes("2020010100000000", v[830..]);
        Encoding.ASCII.GetBytes("0000000000000000", v[847..]);
        Encoding.ASCII.GetBytes("0000000000000000", v[864..]);
        v[881] = 1;                                         // file structure version

        var end = iso.AsSpan(terminator * block, block);
        end[0] = 255;
        Encoding.ASCII.GetBytes("CD001", end[1..]);
        end[6] = 1;

        foreach (var (at, bigEndian) in new[] { (pathL, false), (pathM, true) })
        {
            var p = iso.AsSpan(at * block);
            p[0] = 1;                                       // name length: the root's one byte
            if (bigEndian) { BinaryPrimitives.WriteUInt32BigEndian(p[2..], rootAt); BinaryPrimitives.WriteUInt16BigEndian(p[6..], 1); }
            else { BinaryPrimitives.WriteUInt32LittleEndian(p[2..], rootAt); BinaryPrimitives.WriteUInt16LittleEndian(p[6..], 1); }
        }

        root.CopyTo(iso, rootAt * block);
        Encoding.ASCII.GetBytes(Readme, iso.AsSpan(fileAt * block));
        return iso;

        static byte[] Directory(int self, int file)
        {
            var dir = new byte[block];
            var at = Record(dir, self, block, directory: true, name: [0]);
            at += Record(dir.AsSpan(at), self, block, directory: true, name: [1]);
            Record(dir.AsSpan(at), file, Readme.Length, directory: false, name: Encoding.ASCII.GetBytes("README.TXT;1"));
            return dir;
        }

        static int Record(Span<byte> r, int extent, int length, bool directory, byte[] name)
        {
            var size = 33 + name.Length + ((33 + name.Length) % 2);
            r[0] = (byte)size;
            Both32(r[2..], extent);
            Both32(r[10..], length);
            r[18] = 2020 - 1900; r[19] = 1; r[20] = 1;     // recorded 2020-01-01 00:00:00 UTC
            r[25] = directory ? (byte)2 : (byte)0;
            Both16(r[28..], 1);
            r[32] = (byte)name.Length;
            name.CopyTo(r[33..]);
            return size;
        }

        static void Both16(Span<byte> at, int value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(at, (ushort)value);
            BinaryPrimitives.WriteUInt16BigEndian(at[2..], (ushort)value);
        }

        static void Both32(Span<byte> at, int value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(at, (uint)value);
            BinaryPrimitives.WriteUInt32BigEndian(at[4..], (uint)value);
        }

        static void Padded(Span<byte> at, int size, string text)
        {
            at[..size].Fill((byte)' ');
            Encoding.ASCII.GetBytes(text, at);
        }
    }
}
