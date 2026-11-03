using System.Buffers.Binary;
using System.Text;

namespace Gue.ZVision.Files;

/// <summary>One file in a ZFS archive: ScummVM's <c>ZfsEntryHeader</c>.</summary>
internal sealed record ZfsEntry(string Name, uint Offset, uint Id, uint Size, uint Time, uint Unknown);

/// <summary>
/// A ZFS archive, port of ScummVM's <c>ZfsArchive</c> (<c>zvision/file/zfs_archive.cpp</c>): a
/// header, then blocks of fixed-size entry headers chained by offsets, and the files, optionally
/// XORed with a four-byte key. Names are matched without regard to case.
/// </summary>
internal sealed class ZfsArchive
{
    private const int HeaderSize = 28;
    private const int NameLength = 16;
    private const int EntrySize = NameLength + 20;

    private readonly Func<Stream> _open;
    private readonly Dictionary<string, ZfsEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly byte[] _xorKey = new byte[4];

    /// <param name="name">The archive's file name, for messages.</param>
    /// <param name="open">Opens the archive; called once for the headers and again for each file read.</param>
    public ZfsArchive(string name, Func<Stream> open)
    {
        Name = name;
        _open = open;
        using var stream = open();
        ReadHeaders(stream);
    }

    public string Name { get; }

    public uint Magic { get; private set; }

    public uint FilesPerBlock { get; private set; }

    /// <summary>The count the header gives, which ScummVM does not use.</summary>
    public uint FileCount { get; private set; }

    public bool IsXored => _xorKey[0] + _xorKey[1] + _xorKey[2] + _xorKey[3] != 0;

    public IReadOnlyCollection<ZfsEntry> Entries => _entries.Values;

    public bool HasFile(string name) => _entries.ContainsKey(name);

    public ZfsEntry? GetEntry(string name) => _entries.GetValueOrDefault(name);

    /// <summary>createReadStreamForMember: the file's bytes, decoded when the archive is XORed. Null when absent.</summary>
    public byte[]? Read(string name)
    {
        if (!_entries.TryGetValue(name, out var entry))
        {
            return null;
        }

        var buffer = new byte[entry.Size];
        using (var stream = _open())
        {
            stream.Position = entry.Offset;
            int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);

            // ScummVM's read leaves what is past the end of the archive as malloc gave it; here, zeros
            buffer.AsSpan(read).Clear();
        }

        if (IsXored)
        {
            UnXor(buffer, _xorKey);
        }

        return buffer;
    }

    /// <summary>Decodes data XORed with a repeating four-byte key, in place.</summary>
    public static void UnXor(Span<byte> buffer, ReadOnlySpan<byte> xorKey)
    {
        for (int i = 0; i < buffer.Length; ++i)
        {
            buffer[i] ^= xorKey[i % 4];
        }
    }

    private void ReadHeaders(Stream stream)
    {
        var header = new byte[HeaderSize];
        stream.ReadExactly(header);
        Magic = BinaryPrimitives.ReadUInt32LittleEndian(header);
        FilesPerBlock = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12));
        FileCount = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16));
        header.AsSpan(20, 4).CopyTo(_xorKey);

        var block = new byte[4 + FilesPerBlock * EntrySize];
        var visited = new HashSet<long>();
        uint nextOffset;
        do
        {
            // a chain that loops back on itself would never end; ScummVM trusts the data
            if (!visited.Add(stream.Position))
            {
                throw new InvalidDataException($"{Name}: the entry blocks loop.");
            }

            stream.ReadExactly(block);
            nextOffset = BinaryPrimitives.ReadUInt32LittleEndian(block);
            for (int i = 0; i < FilesPerBlock; ++i)
            {
                var raw = block.AsSpan(4 + i * EntrySize, EntrySize);
                var entry = new ZfsEntry(
                    EntryName(raw[..NameLength]),
                    BinaryPrimitives.ReadUInt32LittleEndian(raw[16..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(raw[20..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(raw[24..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(raw[28..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(raw[32..]));
                if (entry.Size != 0)
                {
                    _entries[entry.Name] = entry;
                }
            }

            stream.Position = nextOffset;
        }
        while (nextOffset != 0);
    }

    /// <summary>readEntryName: at most 16 bytes, null padded.</summary>
    private static string EntryName(ReadOnlySpan<byte> raw)
    {
        int end = raw.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? raw : raw[..end]);
    }
}
