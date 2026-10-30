using System.Buffers.Binary;
using System.Text;
using Gue.Core.Storage;

namespace Gue.ZVision.Tests;

/// <summary>The ISO 9660 reader on a hand-built image; the Grand Inquisitor DVD is in <see cref="RealDataTests"/>.</summary>
public class IsoTests
{
    private const int Sector = 2048;

    private static byte[] Record(string name, int extent, int size, bool directory)
    {
        var id = name switch { "." => new byte[] { 0 }, ".." => [1], _ => Encoding.ASCII.GetBytes(name) };
        var record = new byte[(33 + id.Length + 1) & ~1];
        record[0] = (byte)record.Length;
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(2), extent);
        BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(6), extent);
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(10), size);
        BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(14), size);
        record[25] = directory ? (byte)2 : (byte)0;
        record[32] = (byte)id.Length;
        id.CopyTo(record, 33);
        return record;
    }

    private static void Directory(byte[] image, int sector, params byte[][] records)
    {
        int pos = sector * Sector;
        foreach (var record in records)
        {
            record.CopyTo(image, pos);
            pos += record.Length;
        }
    }

    /// <summary>A root with a file, a file without an extension and a folder holding a mixed-case file.</summary>
    internal static byte[] Build()
    {
        var image = new byte[22 * Sector];
        var readme = "Read me"u8.ToArray();
        var zfs = "archive bytes"u8.ToArray();

        image[16 * Sector] = 1;
        "CD001"u8.CopyTo(image.AsSpan(16 * Sector + 1));
        Encoding.ASCII.GetBytes("TEST_DISC".PadRight(32)).CopyTo(image, 16 * Sector + 40);
        BinaryPrimitives.WriteInt16LittleEndian(image.AsSpan(16 * Sector + 128), Sector);
        Record(".", 18, Sector, true).CopyTo(image, 16 * Sector + 156);
        image[17 * Sector] = 255;
        "CD001"u8.CopyTo(image.AsSpan(17 * Sector + 1));

        Directory(image, 18,
            Record(".", 18, Sector, true), Record("..", 18, Sector, true),
            Record("Game", 19, Sector, true), Record("README.TXT;1", 20, readme.Length, false), Record("NOEXT.;1", 20, 4, false));
        Directory(image, 19,
            Record(".", 19, Sector, true), Record("..", 18, Sector, true), Record("Scripts.Zfs;1", 21, zfs.Length, false));
        readme.CopyTo(image, 20 * Sector);
        zfs.CopyTo(image, 21 * Sector);
        return image;
    }

    [Fact]
    public void ListsEveryFileByItsPathWithoutVersions()
    {
        var image = Build();
        var iso = new IsoGameContainer("test.iso", () => new MemoryStream(image));

        Assert.Equal("TEST_DISC", iso.VolumeId);
        Assert.Equal(["Game/Scripts.Zfs", "NOEXT", "README.TXT"], iso.EnumerateFiles().Order(StringComparer.Ordinal));
        Assert.True(iso.Exists("game\\scripts.zfs"));
        Assert.Equal(13, iso.GetLength("GAME/SCRIPTS.ZFS"));
    }

    [Fact]
    public void OpensAFileAsAWindowOnTheImage()
    {
        var image = Build();
        var iso = new IsoGameContainer("test.iso", () => new MemoryStream(image));

        using var stream = iso.Open("game/scripts.zfs");
        var bytes = new byte[100];
        Assert.Equal(13, stream.ReadAtLeast(bytes, 100, throwOnEndOfStream: false));
        Assert.Equal("archive bytes"u8.ToArray(), bytes[..13]);

        stream.Seek(-5, SeekOrigin.End);
        Assert.Equal((byte)'b', stream.ReadByte());
        Assert.Throws<FileNotFoundException>(() => iso.Open("game/missing"));
    }

    [Fact]
    public void AnImageWithoutAPrimaryDescriptorIsRefused()
    {
        var image = new byte[20 * Sector];
        Assert.Throws<InvalidDataException>(() => new IsoGameContainer("blank.iso", () => new MemoryStream(image)));
    }
}
