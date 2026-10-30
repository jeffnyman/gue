using System.Buffers.Binary;

namespace Gue.Made.Resources;

/// <summary>
/// Reads resources out of a MADE resource archive (rtzcd.prj), port of ScummVM's
/// <c>ResourceReader</c> in <c>made/resource.cpp</c>. Only the archive format of Return to Zork
/// (the "V2" archive) is ported; The Manhole's V1 block files are not.
/// </summary>
public sealed class ResourceReader : IDisposable
{
    /// <summary>Every resource is stored behind a 62-byte header the engine does not read.</summary>
    private const int ResourceHeaderSize = 62;

    /// <summary>ScummVM's cache budget; past it, resources nobody holds are dropped.</summary>
    private const int MaxCacheSize = 1000 * 1024;

    private readonly Stream _stream;
    private readonly Dictionary<uint, List<ResourceSlot>> _slots = [];
    private int _cacheDataSize;

    private sealed class ResourceSlot(uint offset, uint size)
    {
        public uint Offset { get; } = offset;

        public uint Size { get; } = size;

        public Resource? Cached { get; set; }
    }

    public ResourceReader(Stream stream)
    {
        _stream = stream;
        Span<byte> entry = stackalloc byte[24];

        _stream.Position = 0x18; // the archive header, not read
        int indexCount = ReadUInt16();
        for (int i = 0; i < indexCount; i++)
        {
            _stream.ReadExactly(entry);
            uint resType = BinaryPrimitives.ReadUInt32BigEndian(entry);
            uint indexOffs = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);

            // the engine has no use for ARCH, FREE and OMNI
            if (resType is ResourceType.Arch or ResourceType.Free or ResourceType.Omni)
            {
                continue;
            }

            long next = _stream.Position;
            _stream.Position = indexOffs;
            _slots[resType] = LoadIndex();
            _stream.Position = next;
        }
    }

    /// <summary>The resource types the archive holds.</summary>
    public IEnumerable<uint> Types => _slots.Keys;

    /// <summary>The number of slots of a type. Index 0 is never a valid resource.</summary>
    public int Count(uint resType) => _slots.TryGetValue(resType, out var slots) ? slots.Count : 0;

    public PictureResource? GetPicture(int index) => Get<PictureResource>(ResourceType.Flex, index);

    public AnimationResource? GetAnimation(int index) => Get<AnimationResource>(ResourceType.Anim, index);

    public Sound.SoundResource? GetSound(int index) => Get<Sound.SoundResource>(ResourceType.Snds, index);

    public MenuResource? GetMenu(int index) => Get<MenuResource>(ResourceType.Menu, index);

    public FontResource? GetFont(int index) => Get<FontResource>(ResourceType.Font, index);

    public GenericResource? GetXmidi(int index) => Get<GenericResource>(ResourceType.Xmid, index);

    public GenericResource? GetMidi(int index) => Get<GenericResource>(ResourceType.Midi, index);

    /// <summary>The bytes of a resource, without its header, or null for an empty or missing slot.</summary>
    public byte[]? GetRaw(uint resType, int index)
    {
        var slot = Slot(resType, index);
        return slot is null ? null : Read(slot);
    }

    public void Dispose() => _stream.Dispose();

    private T? Get<T>(uint resType, int index)
        where T : Resource, new()
    {
        var slot = Slot(resType, index);
        if (slot is null)
        {
            return null;
        }

        if (slot.Cached is T cached)
        {
            return cached;
        }

        var resource = new T();
        resource.Load(Read(slot));
        AddToCache(slot, resource);
        return resource;
    }

    private ResourceSlot? Slot(uint resType, int index)
    {
        if (!_slots.TryGetValue(resType, out var slots) || index < 1 || index >= slots.Count)
        {
            return null;
        }

        var slot = slots[index];
        return slot.Size > ResourceHeaderSize ? slot : null;
    }

    private byte[] Read(ResourceSlot slot)
    {
        var buffer = new byte[slot.Size - ResourceHeaderSize];
        _stream.Position = slot.Offset + ResourceHeaderSize;
        _stream.ReadExactly(buffer);
        return buffer;
    }

    private List<ResourceSlot> LoadIndex()
    {
        Span<byte> header = stackalloc byte[22];
        _stream.ReadExactly(header); // "INDX", index size, unknown, resource type, two counts, unknown count
        int count = Math.Max(BinaryPrimitives.ReadUInt16LittleEndian(header[16..]), BinaryPrimitives.ReadUInt16LittleEndian(header[18..]));

        var slots = new List<ResourceSlot>(count);
        Span<byte> entry = stackalloc byte[8];
        for (int i = 0; i < count; i++)
        {
            _stream.ReadExactly(entry);
            slots.Add(new ResourceSlot(BinaryPrimitives.ReadUInt32LittleEndian(entry), BinaryPrimitives.ReadUInt32LittleEndian(entry[4..])));
        }

        return slots;
    }

    /// <summary>
    /// ScummVM counts references and purges unreferenced resources when the cache passes its
    /// budget. The garbage collector keeps anything still held, so here a purge just forgets them all.
    /// </summary>
    private void AddToCache(ResourceSlot slot, Resource resource)
    {
        _cacheDataSize += (int)slot.Size;
        if (_cacheDataSize >= MaxCacheSize)
        {
            foreach (var other in _slots.Values.SelectMany(s => s))
            {
                other.Cached = null;
            }

            _cacheDataSize = (int)slot.Size;
        }

        slot.Cached = resource;
    }

    private int ReadUInt16()
    {
        Span<byte> buffer = stackalloc byte[2];
        _stream.ReadExactly(buffer);
        return BinaryPrimitives.ReadUInt16LittleEndian(buffer);
    }
}
