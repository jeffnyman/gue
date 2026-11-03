using System.Buffers.Binary;
using System.Text;
using Gue.Core.Storage;

namespace Gue.Made.Database;

/// <summary>
/// A database object, port of ScummVM's <c>ObjectV3</c> (<c>made/database.cpp</c>). An object is
/// a 6-byte header (flags, class, size or two property counts) and its data. Constant objects own
/// a copy of their bytes; variable objects are views into the game state, so saving the game
/// state saves them.
/// </summary>
/// <remarks>
/// Classes: 0x7FFF is a byte array (strings and script code), 0x7FFE a word array, and anything
/// lower an object whose class is the index of its parent.
/// </remarks>
internal sealed class MadeObject
{
    public const ushort ByteArrayClass = 0x7FFF;
    public const ushort WordArrayClass = 0x7FFE;

    internal MadeObject(byte[] buffer, int offset)
    {
        Buffer = buffer;
        Offset = offset;
    }

    /// <summary>The bytes the object lives in: its own copy, or the game state.</summary>
    internal byte[] Buffer { get; }

    /// <summary>Where the object's header starts in <see cref="Buffer"/>.</summary>
    internal int Offset { get; }

    /// <summary>Where the object's data starts in <see cref="Buffer"/>.</summary>
    internal int DataOffset => Offset + 6;

    public ushort Flags => BinaryPrimitives.ReadUInt16LittleEndian(Buffer.AsSpan(Offset));

    public ushort Class => BinaryPrimitives.ReadUInt16LittleEndian(Buffer.AsSpan(Offset + 2));

    public ushort Size => BinaryPrimitives.ReadUInt16LittleEndian(Buffer.AsSpan(Offset + 4));

    public byte Count1 => Buffer[Offset + 4];

    public byte Count2 => Buffer[Offset + 5];

    /// <summary>Flag bit 0 clear: the object came from the constant area of the file.</summary>
    public bool IsConstant => (Flags & 1) == 0;

    public bool IsObject => Class < WordArrayClass;

    /// <summary>The object's data, header excluded.</summary>
    public Span<byte> Data => Buffer.AsSpan(DataOffset, DataLength);

    /// <summary>Header included, as ObjectV3::load counts it.</summary>
    public int TotalSize => DataLength + 6;

    private int DataLength => Class switch
    {
        ByteArrayClass => Size,
        WordArrayClass => Size * 2,
        _ => (Count1 + Count2) * 2,
    };

    /// <summary>The string a byte array holds, up to its NUL, one char per byte; null for anything else.</summary>
    public string? GetString()
    {
        if (Class != ByteArrayClass)
        {
            return null;
        }

        var data = Data;
        int end = data.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? data : data[..end]);
    }

    /// <summary>strncpy into a byte array: pads with NULs, and a string as long as the array gets no terminator.</summary>
    public void SetString(string? text)
    {
        if (Class != ByteArrayClass)
        {
            return;
        }

        var data = Data;
        if (text is null)
        {
            if (data.Length > 0)
            {
                data[0] = 0;
            }

            return;
        }

        data.Clear();
        int count = Math.Min(text.Length, data.Length);
        for (int i = 0; i < count; i++)
        {
            if (text[i] == '\0')
            {
                break;
            }

            data[i] = (byte)text[i];
        }
    }

    public short VectorSize => Class switch
    {
        ByteArrayClass or WordArrayClass => (short)Size,
        < WordArrayClass => (short)(Count1 + Count2),
        _ => throw new InvalidOperationException("Unknown object class."),
    };

    public short GetVectorItem(int index) => Class == ByteArrayClass
        ? Buffer[DataOffset + index]
        : BinaryPrimitives.ReadInt16LittleEndian(Buffer.AsSpan(DataOffset + index * 2));

    public void SetVectorItem(int index, short value)
    {
        if (Class == ByteArrayClass)
        {
            Buffer[DataOffset + index] = (byte)value;
        }
        else
        {
            BinaryPrimitives.WriteInt16LittleEndian(Buffer.AsSpan(DataOffset + index * 2), value);
        }
    }
}

/// <summary>Where a property's value lives: ScummVM keeps an <c>int16*</c>, here a buffer and a byte offset.</summary>
internal readonly record struct PropertyRef(byte[] Buffer, int Offset)
{
    public short Value
    {
        get => BinaryPrimitives.ReadInt16LittleEndian(Buffer.AsSpan(Offset));
        set => BinaryPrimitives.WriteInt16LittleEndian(Buffer.AsSpan(Offset), value);
    }
}

/// <summary>
/// The game database of Return to Zork (an "ADVSYS" file, version 209), port of ScummVM's
/// <c>GameDatabase</c> and <c>GameDatabaseV3</c>. It holds the objects, which include the script
/// code, and the game state: the variables and the variable objects, which is all a save stores.
/// </summary>
internal sealed class GameDatabase
{
    private const uint SaveTag = 'S' << 24 | 'G' << 16 | 'A' << 8 | 'M';
    private const int DescriptionSize = 64;

    private readonly byte[] _file;
    private readonly List<MadeObject> _objects = [];
    private readonly Dictionary<uint, PropertyRef?> _propertyCache = [];
    private readonly int _gameStateOffs;
    private readonly byte[] _gameState;

    /// <summary>Loads a database from its bytes: rtzcd.dat as it is, or as unpacked from rtzcd.red.</summary>
    public GameDatabase(byte[] file)
    {
        _file = file;
        var header = file.AsSpan();
        if (Encoding.ASCII.GetString(header[..6]) != "ADVSYS")
        {
            throw new InvalidDataException("Unexpected database header, expected ADVSYS.");
        }

        Version = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
        if (Version != 209)
        {
            throw new InvalidDataException($"Database version {Version}: Return to Zork's is 209 (210 is the Richard Scarry discs').");
        }

        var name = header.Slice(10, 18);
        int end = name.IndexOf((byte)0);
        Name = Encoding.ASCII.GetString(end < 0 ? name : name[..end]);

        // after the name: an unknown word, always 1
        int objectIndexOffs = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[30..]);
        int objectCount = BinaryPrimitives.ReadUInt16LittleEndian(header[34..]);
        _gameStateOffs = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[36..]);
        int gameStateSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[40..]);
        int objectsOffs = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[44..]);
        MainCodeObjectIndex = BinaryPrimitives.ReadInt16LittleEndian(header[52..]);

        _gameState = header.Slice(_gameStateOffs, gameStateSize).ToArray();

        for (int i = 0; i < objectCount; i++)
        {
            uint objectOffs = BinaryPrimitives.ReadUInt32LittleEndian(header[(objectIndexOffs + i * 4)..]);

            // the low bit marks a constant object, read from the file; variable objects live in the game state
            if ((objectOffs & 1) != 0)
            {
                int start = objectsOffs + (int)(objectOffs ^ 1);
                var view = new MadeObject(file, start);
                _objects.Add(new MadeObject(header.Slice(start, view.TotalSize).ToArray(), 0));
            }
            else
            {
                _objects.Add(new MadeObject(_gameState, (int)objectOffs));
            }
        }
    }

    public int Version { get; }

    public string Name { get; }

    public short MainCodeObjectIndex { get; }

    public int ObjectCount => _objects.Count;

    public int GameStateSize => _gameState.Length;

    /// <summary>Objects are numbered from 1; anything else gives null.</summary>
    public MadeObject? GetObject(int index) => index >= 1 && index <= _objects.Count ? _objects[index - 1] : null;

    public short GetVar(int index) => BinaryPrimitives.ReadInt16LittleEndian(_gameState.AsSpan(index * 2));

    public void SetVar(int index, short value) => BinaryPrimitives.WriteInt16LittleEndian(_gameState.AsSpan(index * 2), value);

    /// <summary>The object's string, or empty for an index with no object.</summary>
    public string? GetObjectString(int index) => GetObject(index) is { } obj ? obj.GetString() : string.Empty;

    public void SetObjectString(int index, string? text) => GetObject(index)?.SetString(text);

    public short GetObjectProperty(short objectIndex, short propertyId)
    {
        if (objectIndex == 0)
        {
            return 0;
        }

        return FindObjectPropertyCached(objectIndex, propertyId) is { } property ? property.Value : (short)0;
    }

    /// <summary>
    /// Writes a property and returns the value, or 0 when the property is not found. ScummVM would
    /// refuse to write a constant property, but its cached lookup always reports the property as
    /// writable, so in practice every write goes through; this does the same.
    /// </summary>
    public short SetObjectProperty(short objectIndex, short propertyId, short value)
    {
        if (objectIndex == 0)
        {
            return 0;
        }

        if (FindObjectPropertyCached(objectIndex, propertyId) is not { } property)
        {
            return 0;
        }

        property.Value = value;
        return value;
    }

    /// <summary>Puts the game state back as the file has it, for a restart.</summary>
    public void Reload()
    {
        _file.AsSpan(_gameStateOffs, _gameState.Length).CopyTo(_gameState);
        _propertyCache.Clear();
    }

    /// <summary>ScummVM's save format: "SGAM", the size, the game's save version, a 64-byte description, the game state.</summary>
    public short SaveGame(ISaveStore saves, string fileName, string? description, short version)
    {
        try
        {
            using var stream = saves.OpenWrite(fileName);
            Span<byte> header = stackalloc byte[10 + DescriptionSize];
            BinaryPrimitives.WriteUInt32BigEndian(header, SaveTag);
            BinaryPrimitives.WriteUInt32LittleEndian(header[4..], (uint)(4 + 4 + 2 + _gameState.Length));
            BinaryPrimitives.WriteInt16LittleEndian(header[8..], version);

            // strlcpy: at most 63 characters and a terminator
            var desc = header[10..];
            var text = description ?? string.Empty;
            for (int i = 0; i < Math.Min(text.Length, DescriptionSize - 1); i++)
            {
                desc[i] = (byte)text[i];
            }

            stream.Write(header);
            stream.Write(_gameState);
            return 0;
        }
        catch (IOException)
        {
            return 6;
        }
    }

    /// <summary>Restores the game state from a save; 0 on success, 1 on any failure.</summary>
    public short LoadGame(ISaveStore saves, string fileName, short version)
    {
        if (OpenSave(saves, fileName, version, out var save) is not { } stream || save.Size != 4 + 4 + 2 + _gameState.Length)
        {
            return 1;
        }

        using (stream)
        {
            stream.ReadExactly(_gameState);
        }

        _propertyCache.Clear();
        return 0;
    }

    /// <summary>The description of a save, or null when there is no usable save under that name.</summary>
    public string? GetSavegameDescription(ISaveStore saves, string fileName, short version)
    {
        if (OpenSave(saves, fileName, version, out var save) is not { } stream)
        {
            return null;
        }

        using (stream)
        {
            return save.Size == stream.Length - DescriptionSize ? save.Description : null;
        }
    }

    private static Stream? OpenSave(ISaveStore saves, string fileName, short version, out (uint Size, string Description) save)
    {
        save = default;
        if (saves.OpenRead(fileName) is not { } raw)
        {
            return null;
        }

        var stream = SaveCompression.Unwrap(raw);
        Span<byte> header = stackalloc byte[10 + DescriptionSize];
        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) != header.Length
            || BinaryPrimitives.ReadUInt32BigEndian(header) != SaveTag
            || BinaryPrimitives.ReadInt16LittleEndian(header[8..]) != version)
        {
            stream.Dispose();
            return null;
        }

        var desc = header[10..];
        int end = desc.IndexOf((byte)0);
        save = (BinaryPrimitives.ReadUInt32LittleEndian(header[4..]), Encoding.Latin1.GetString(end < 0 ? desc : desc[..end]));
        return stream;
    }

    private PropertyRef? FindObjectPropertyCached(short objectIndex, short propertyId)
    {
        uint id = (uint)(ushort)objectIndex << 16 | (ushort)propertyId;
        if (!_propertyCache.TryGetValue(id, out var property))
        {
            property = FindObjectProperty(objectIndex, propertyId);
            _propertyCache[id] = property;
        }

        return property;
    }

    /// <summary>
    /// GameDatabaseV3::findObjectProperty. An object's data is <c>count1</c> values followed by
    /// <c>count2</c> property ids (bit 14: the value is an index into the game state; bit 15, in a
    /// class: the value is the class's own, not one each instance carries). The search walks from
    /// the object up through its classes.
    /// </summary>
    private PropertyRef? FindObjectProperty(short objectIndex, short propertyId)
    {
        var obj = GetObject(objectIndex) ?? throw new InvalidOperationException($"findObjectProperty({objectIndex:X4}, {propertyId:X4}): no such object.");
        if (!obj.IsObject)
        {
            throw new InvalidOperationException($"findObjectProperty({objectIndex:X4}, {propertyId:X4}): not an object (type {obj.Class:X4}).");
        }

        // ScummVM walks int16 pointers; these are byte offsets into each object's buffer
        var instance = obj;
        int prop = obj.DataOffset;
        int count1 = obj.Count1;
        int count2 = obj.Count2;
        int propPtr1 = prop + count1 * 2;
        int propPtr2 = prop + count2 * 2;

        for (; count2 > 0; count2--)
        {
            int id = Word(obj.Buffer, prop);
            if ((id & 0x3FFF) == propertyId)
            {
                return (id & 0x4000) != 0 ? StateRef(Word(obj.Buffer, propPtr1)) : new PropertyRef(obj.Buffer, propPtr1);
            }

            prop += 2;
            propPtr1 += 2;
        }

        int parentObjectIndex = obj.Class;
        while (parentObjectIndex != 0)
        {
            obj = GetObject(parentObjectIndex)!;
            prop = obj.DataOffset;
            count1 = obj.Count1;
            count2 = obj.Count2;

            // instance values: in the original object, at the same distance from its count2 slots
            propPtr1 = propPtr2 + (count1 - count2) * 2;
            int propertyPtr = prop + count1 * 2;

            for (; count2 > 0; count2--)
            {
                int id = Word(obj.Buffer, prop);
                if ((id & 0x8000) == 0)
                {
                    if ((id & 0x3FFF) == propertyId)
                    {
                        return (id & 0x4000) != 0 ? StateRef(Word(instance.Buffer, propPtr1)) : new PropertyRef(instance.Buffer, propPtr1);
                    }

                    propPtr1 += 2;
                }
                else if ((id & 0x3FFF) == propertyId)
                {
                    return (id & 0x4000) != 0 ? StateRef(Word(obj.Buffer, propertyPtr)) : new PropertyRef(obj.Buffer, propertyPtr);
                }

                prop += 2;
                propertyPtr += 2;
            }

            parentObjectIndex = obj.Class;
        }

        return null;
    }

    private PropertyRef StateRef(int wordIndex) => new(_gameState, wordIndex * 2);

    private static ushort Word(byte[] buffer, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(offset));
}
