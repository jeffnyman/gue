using System.Buffers.Binary;
using System.Text;
using Gue.ZVision.Files;

namespace Gue.ZVision.Tests;

public class ZfsArchiveTests
{
    private const int EntrySize = 36;

    /// <summary>A ZFS archive with two blocks of two entry headers each, the files XORed with <paramref name="key"/>.</summary>
    internal static byte[] Build(byte[] key, params (string Name, byte[] Data)[] files)
    {
        const int filesPerBlock = 2;
        int blocks = (files.Length + filesPerBlock - 1) / filesPerBlock;
        int blockSize = 4 + filesPerBlock * EntrySize;
        int dataStart = 28 + blocks * blockSize;
        var archive = new byte[dataStart + files.Sum(f => f.Data.Length)];
        var span = archive.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0x4653465A);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], 16);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], filesPerBlock);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], (uint)files.Length);
        key.CopyTo(span[20..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)dataStart);

        int data = dataStart;
        for (int b = 0; b < blocks; b++)
        {
            int block = 28 + b * blockSize;
            BinaryPrimitives.WriteUInt32LittleEndian(span[block..], b + 1 < blocks ? (uint)(block + blockSize) : 0);
            for (int i = 0; i < filesPerBlock && b * filesPerBlock + i < files.Length; i++)
            {
                var (name, bytes) = files[b * filesPerBlock + i];
                var entry = span.Slice(block + 4 + i * EntrySize, EntrySize);
                Encoding.ASCII.GetBytes(name).CopyTo(entry);
                BinaryPrimitives.WriteUInt32LittleEndian(entry[16..], (uint)data);
                BinaryPrimitives.WriteUInt32LittleEndian(entry[20..], (uint)(b * filesPerBlock + i));
                BinaryPrimitives.WriteUInt32LittleEndian(entry[24..], (uint)bytes.Length);
                bytes.CopyTo(span[data..]);
                ZfsArchive.UnXor(span.Slice(data, bytes.Length), key);
                data += bytes.Length;
            }
        }

        return archive;
    }

    [Fact]
    public void ReadsEveryBlockOfHeadersAndDecodesTheFiles()
    {
        byte[] key = [0x12, 0x34, 0x56, 0x78];
        var bytes = Build(key, ("one.scr", "first file"u8.ToArray()), ("TWO.TGA", [1, 2, 3, 4, 5, 6]), ("three.raw", "third"u8.ToArray()));
        var archive = new ZfsArchive("test.zfs", () => new MemoryStream(bytes));

        Assert.True(archive.IsXored);
        Assert.Equal(3, archive.Entries.Count);
        Assert.Equal("first file"u8.ToArray(), archive.Read("ONE.SCR"));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, archive.Read("two.tga"));
        Assert.Equal("third"u8.ToArray(), archive.Read("three.raw"));
        Assert.Null(archive.Read("four.raw"));
    }

    [Fact]
    public void EmptyEntriesAreNotFilesAndAZeroKeyMeansPlain()
    {
        var bytes = Build([0, 0, 0, 0], ("cursor.tga", "plain"u8.ToArray()), ("empty", []));
        var archive = new ZfsArchive("cursor.zfs", () => new MemoryStream(bytes));

        Assert.False(archive.IsXored);
        Assert.Single(archive.Entries);
        Assert.False(archive.HasFile("empty"));
        Assert.Equal("plain"u8.ToArray(), archive.Read("cursor.tga"));
    }
}
