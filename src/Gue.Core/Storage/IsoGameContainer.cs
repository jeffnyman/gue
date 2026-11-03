using System.Buffers.Binary;
using System.Text;

namespace Gue.Core.Storage;

/// <summary>
/// The files of an ISO 9660 disc image, read in place: every file at every depth, named by its
/// forward-slash path from the top of the disc ("ZGI/zgi_e/scripts.zfs") with the ";1" version
/// dropped, and matched without regard to case. Like a folder tree from a browser upload, it is
/// meant to be searched with <see cref="Hosting.EngineRegistry.DetectAllInContainer"/> and seen a
/// folder at a time through <see cref="SubfolderGameContainer"/>.
/// </summary>
/// <remarks>
/// Only the primary volume descriptor's ISO 9660 tree is read, which is all the Zork Grand
/// Inquisitor DVD needs (its names are mixed case there already); Joliet, Rock Ridge and the UDF
/// bridge are not. A file recorded in several extents is opened only when they are contiguous.
/// </remarks>
public sealed class IsoGameContainer : IGameContainer
{
    private const int SystemAreaSectors = 16;
    private const int SectorSize = 2048;
    private const byte DescriptorPrimary = 1;
    private const byte DescriptorTerminator = 255;
    private const byte FlagDirectory = 0x02;
    private const byte FlagMultiExtent = 0x80;

    private readonly Func<Stream> _openImage;
    private readonly Dictionary<string, (long Offset, long Length)> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the directory tree of the image at <paramref name="path"/>.</summary>
    public IsoGameContainer(string path)
        : this(Path.GetFileName(path), () => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess))
    {
    }

    /// <param name="name">What to call the disc.</param>
    /// <param name="openImage">Opens the image; called once to read the tree and again for every file opened.</param>
    public IsoGameContainer(string name, Func<Stream> openImage)
    {
        _openImage = openImage;
        Name = name;
        using var image = openImage();
        ReadTree(image);
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <summary>The volume identifier from the primary volume descriptor, e.g. "ZGI_DVD".</summary>
    public string VolumeId { get; private set; } = string.Empty;

    /// <inheritdoc />
    public IEnumerable<string> EnumerateFiles() => _files.Keys;

    /// <inheritdoc />
    public bool Exists(string name) => _files.ContainsKey(Normalize(name));

    /// <inheritdoc />
    public long GetLength(string name) => Resolve(name).Length;

    /// <inheritdoc />
    public Stream Open(string name)
    {
        var (offset, length) = Resolve(name);
        return new WindowStream(_openImage(), offset, length);
    }

    private static string Normalize(string name) => name.Replace('\\', '/').TrimStart('/');

    private (long Offset, long Length) Resolve(string name)
        => _files.TryGetValue(Normalize(name), out var file) ? file : throw new FileNotFoundException(name);

    private void ReadTree(Stream image)
    {
        var sector = new byte[SectorSize];
        for (long index = SystemAreaSectors; ; index++)
        {
            image.Position = index * SectorSize;
            image.ReadExactly(sector);
            if (sector[0] == DescriptorTerminator || !sector.AsSpan(1, 5).SequenceEqual("CD001"u8))
            {
                throw new InvalidDataException($"{Name}: no ISO 9660 primary volume descriptor.");
            }

            if (sector[0] == DescriptorPrimary)
            {
                break;
            }
        }

        VolumeId = Encoding.ASCII.GetString(sector, 40, 32).TrimEnd(' ', '\0');
        int blockSize = BinaryPrimitives.ReadUInt16LittleEndian(sector.AsSpan(128));
        var root = sector.AsSpan(156, 34);
        var pending = new Queue<(string Prefix, long Extent, long Length)>();
        pending.Enqueue((string.Empty, BinaryPrimitives.ReadUInt32LittleEndian(root[2..]), BinaryPrimitives.ReadUInt32LittleEndian(root[10..])));
        var seen = new HashSet<long>();

        while (pending.TryDequeue(out var directory))
        {
            if (!seen.Add(directory.Extent))
            {
                continue;
            }

            var records = new byte[directory.Length];
            image.Position = directory.Extent * blockSize;
            image.ReadExactly(records);

            string? multiName = null;
            for (int pos = 0; pos < records.Length;)
            {
                int length = records[pos];
                if (length == 0)
                {
                    // records do not cross a sector; the rest of this one is padding
                    pos = (pos / SectorSize + 1) * SectorSize;
                    continue;
                }

                var record = records.AsSpan(pos, Math.Min(length, records.Length - pos));
                pos += length;
                if (record.Length < 34)
                {
                    break;
                }

                long extent = BinaryPrimitives.ReadUInt32LittleEndian(record[2..]);
                long size = BinaryPrimitives.ReadUInt32LittleEndian(record[10..]);
                byte flags = record[25];
                var rawName = record.Slice(33, Math.Min(record[32], record.Length - 33));
                if (rawName.Length == 1 && rawName[0] <= 1)
                {
                    continue; // "." and ".."
                }

                string name = FileName(rawName);
                string path = directory.Prefix + name;
                if ((flags & FlagDirectory) != 0)
                {
                    pending.Enqueue((path + "/", extent, size));
                }
                else if (multiName == path && _files.TryGetValue(path, out var first) && first.Offset + first.Length == extent * blockSize)
                {
                    // a later extent of a file recorded in several, continuing the first
                    _files[path] = (first.Offset, first.Length + size);
                }
                else
                {
                    _files[path] = (extent * blockSize, size);
                }

                multiName = (flags & FlagMultiExtent) != 0 ? path : null;
            }
        }
    }

    /// <summary>A file identifier without its ";1" version and the "." of a name with no extension.</summary>
    private static string FileName(ReadOnlySpan<byte> raw)
    {
        string name = Encoding.Latin1.GetString(raw);
        int version = name.IndexOf(';');
        if (version >= 0)
        {
            name = name[..version];
        }

        return name.TrimEnd('.');
    }
}
