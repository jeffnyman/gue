using System.Buffers.Binary;
using System.Text;

namespace Gue.ZMachine.Fonts;

/// <summary>
/// The tables of a TrueType (<c>glyf</c>-outline sfnt) font that <see cref="TrueTypeFont"/> needs,
/// read the way FreeType's sfnt and truetype modules read them: <c>head</c>, <c>hhea</c>,
/// <c>hmtx</c>, <c>maxp</c>, <c>loca</c>, <c>glyf</c>, <c>cmap</c> (formats 4 and 12), <c>OS/2</c>,
/// <c>post</c>, <c>name</c>, and the optional <c>VDMX</c>, <c>kern</c> (format 0) and <c>hdmx</c>.
/// </summary>
internal sealed class TrueTypeFontFile
{
    private readonly byte[] _data;
    private readonly Dictionary<string, (int Offset, int Length)> _tables = new(StringComparer.Ordinal);
    private readonly int _glyfOffset;
    private readonly int _glyfLength;
    private readonly int[] _loca;
    private readonly int _numberOfHMetrics;
    private readonly int _hmtxOffset;
    private readonly int _hmtxLength;
    private readonly int _cmapOffset;
    private readonly int _cmapFormat;
    private readonly KernSubtable[] _kern;
    private readonly int _hdmxOffset;
    private readonly int _hdmxRecords;
    private readonly int _hdmxRecordSize;

    private TrueTypeFontFile(byte[] data)
    {
        _data = data;

        // the offset table, or a TrueType collection's first font
        int start = 0;
        if (Tag(0) == "ttcf")
        {
            start = (int)U32(12);
        }

        uint version = U32(start);
        if (version != 0x00010000 && version != 0x74727565)
        {
            throw new InvalidDataException("Not a TrueType font");
        }

        int numTables = U16(start + 4);
        for (int i = 0; i < numTables; i++)
        {
            int record = start + 12 + i * 16;
            int offset = (int)U32(record + 8);
            int length = (int)U32(record + 12);
            if (offset < 0 || length < 0 || offset > data.Length)
            {
                continue;
            }

            // FreeType clamps a table running past the end of the file
            _tables[Tag(record)] = (offset, Math.Min(length, data.Length - offset));
        }

        // head
        int head = Require("head", 54);
        HeadFlags = U16(head + 16);
        UnitsPerEm = U16(head + 18);
        if (UnitsPerEm < 16 || UnitsPerEm > 16384)
        {
            throw new InvalidDataException("Bad unitsPerEm");
        }

        MacStyle = U16(head + 44);
        bool longLoca = S16(head + 50) != 0;

        // maxp
        int maxp = Require("maxp", 6);
        NumGlyphs = U16(maxp + 4);

        // hhea and hmtx
        int hhea = Require("hhea", 36);
        HheaAscender = S16(hhea + 4);
        HheaDescender = S16(hhea + 6);
        HheaLineGap = S16(hhea + 8);
        AdvanceWidthMax = U16(hhea + 10);
        _numberOfHMetrics = U16(hhea + 34);
        (_hmtxOffset, _hmtxLength) = _tables.TryGetValue("hmtx", out var hmtx) ? hmtx : (0, 0);
        _numberOfHMetrics = Math.Min(_numberOfHMetrics, _hmtxLength / 4);

        // OS/2 (the version 0 fields are all we use)
        if (_tables.TryGetValue("OS/2", out var os2) && os2.Length >= 78)
        {
            HasOs2 = true;
            FsSelection = U16(os2.Offset + 62);
            TypoAscender = S16(os2.Offset + 68);
            TypoDescender = S16(os2.Offset + 70);
            TypoLineGap = S16(os2.Offset + 72);
            WinAscent = U16(os2.Offset + 74);
            WinDescent = U16(os2.Offset + 76);
        }

        if (_tables.TryGetValue("post", out var post) && post.Length >= 16)
        {
            IsFixedPitch = U32(post.Offset + 12) != 0;
        }

        // loca and glyf
        (_glyfOffset, _glyfLength) = _tables.TryGetValue("glyf", out var glyf) ? glyf : throw new InvalidDataException("No glyf table");
        var (locaOffset, locaLength) = _tables.TryGetValue("loca", out var loca) ? loca : throw new InvalidDataException("No loca table");
        int entries = Math.Min(NumGlyphs + 1, locaLength / (longLoca ? 4 : 2));
        _loca = new int[entries];
        for (int i = 0; i < entries; i++)
        {
            _loca[i] = longLoca ? (int)U32(locaOffset + i * 4) : U16(locaOffset + i * 2) * 2;
        }

        (_cmapOffset, _cmapFormat) = SelectCmap();
        _kern = ReadKern();
        if (_tables.TryGetValue("hdmx", out var hdmx) && hdmx.Length >= 8)
        {
            _hdmxOffset = hdmx.Offset;
            _hdmxRecords = U16(hdmx.Offset + 2);
            _hdmxRecordSize = (int)U32(hdmx.Offset + 4);
        }

        FamilyName = ReadFamilyName();
    }

    public int UnitsPerEm { get; }

    /// <summary>head.flags; bit 3 asks for integer ppem.</summary>
    public int HeadFlags { get; }

    public int MacStyle { get; }

    public int NumGlyphs { get; }

    public short HheaAscender { get; }

    public short HheaDescender { get; }

    public short HheaLineGap { get; }

    public int AdvanceWidthMax { get; }

    public bool HasOs2 { get; }

    public int FsSelection { get; }

    public short TypoAscender { get; }

    public short TypoDescender { get; }

    public short TypoLineGap { get; }

    public int WinAscent { get; }

    public int WinDescent { get; }

    public bool IsFixedPitch { get; }

    public string FamilyName { get; }

    /// <summary>The font has a usable 'kern' table: FT_HAS_KERNING.</summary>
    public bool HasKerning => _kern.Length > 0;

    public bool HasTable(string tag) => _tables.ContainsKey(tag);

    public static TrueTypeFontFile Parse(byte[] data) => new(data);

    // face->ascender/descender/height as sfnt_load_face sets them: hhea, else OS/2 typo, else win
    public (int Ascender, int Descender, int Height) FaceVerticalMetrics()
    {
        int ascender = HheaAscender;
        int descender = HheaDescender;
        int height = ascender - descender + HheaLineGap;
        if (ascender == 0 && descender == 0 && HasOs2)
        {
            if (TypoAscender != 0 || TypoDescender != 0)
            {
                ascender = TypoAscender;
                descender = TypoDescender;
                height = ascender - descender + TypoLineGap;
            }
            else
            {
                ascender = (short)WinAscent;
                descender = -(short)WinDescent;
                height = ascender - descender;
            }
        }

        return (ascender, descender, height);
    }

    /// <summary>The advance width and left side bearing of a glyph, in font units.</summary>
    public (int Advance, int LeftSideBearing) HorizontalMetrics(int glyph)
    {
        if (_numberOfHMetrics == 0)
        {
            return (0, 0);
        }

        if (glyph < _numberOfHMetrics)
        {
            return (U16(_hmtxOffset + glyph * 4), S16(_hmtxOffset + glyph * 4 + 2));
        }

        // the glyphs past the long metrics share the last advance and have only a bearing
        int advance = U16(_hmtxOffset + (_numberOfHMetrics - 1) * 4);
        int lsbOffset = _numberOfHMetrics * 4 + (glyph - _numberOfHMetrics) * 2;
        return (advance, lsbOffset + 2 <= _hmtxLength ? S16(_hmtxOffset + lsbOffset) : 0);
    }

    /// <summary>The glyph's data in 'glyf' (empty for a glyph without an outline).</summary>
    public ReadOnlySpan<byte> GlyphData(int glyph)
    {
        if (glyph < 0 || glyph + 1 >= _loca.Length)
        {
            return default;
        }

        int start = _loca[glyph];
        int end = _loca[glyph + 1];
        if (end <= start || start >= _glyfLength)
        {
            return default;
        }

        end = Math.Min(end, _glyfLength);
        return _data.AsSpan(_glyfOffset + start, end - start);
    }

    /// <summary>FT_Get_Char_Index on the Unicode charmap FreeType selects; 0 if none.</summary>
    public int GlyphIndex(int codePoint)
    {
        if (_cmapOffset == 0 || codePoint < 0)
        {
            return 0;
        }

        int glyph = _cmapFormat switch
        {
            4 => Cmap4(codePoint),
            12 => Cmap12(codePoint),
            _ => 0,
        };
        return glyph < NumGlyphs ? glyph : 0;
    }

    /// <summary>The raw kerning of a pair in font units, as tt_face_get_kerning sums it.</summary>
    public int Kerning(int left, int right)
    {
        uint key = ((uint)left << 16) | (uint)right;
        int result = 0;
        foreach (var table in _kern)
        {
            int lo = 0, hi = table.Pairs - 1, value = 0;
            bool found = false;
            while (lo <= hi)
            {
                int mid = (lo + hi) >>> 1;
                int pair = table.Offset + mid * 6;
                uint midKey = U32(pair);
                if (midKey == key)
                {
                    value = S16(pair + 4);
                    found = true;
                    break;
                }

                if (midKey < key)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            if (!found && !table.Sorted)
            {
                for (int i = 0; i < table.Pairs; i++)
                {
                    if (U32(table.Offset + i * 6) == key)
                    {
                        value = S16(table.Offset + i * 6 + 4);
                        break;
                    }
                }
            }

            // coverage bit 3: override the accumulated value
            result = table.Override ? value : result + value;
        }

        return result;
    }

    /// <summary>tt_face_get_device_metrics: the hdmx advance of a glyph at a ppem, or null.</summary>
    public int? DeviceAdvance(int ppem, int glyph)
    {
        if (_hdmxRecordSize <= 0 || glyph < 0 || glyph >= NumGlyphs)
        {
            return null;
        }

        for (int i = 0; i < _hdmxRecords; i++)
        {
            int record = _hdmxOffset + 8 + i * _hdmxRecordSize;
            if (record + 2 + NumGlyphs > _data.Length)
            {
                break;
            }

            if (_data[record] == ppem)
            {
                return _data[record + 2 + glyph];
            }
        }

        return null;
    }

    /// <summary>
    /// readPointSizeFromVDMXTable: the point size whose VDMX yMax - yMin is the height, for the 1:1
    /// (or default) ratio; 0 when there is no table or no such size.
    /// </summary>
    public int VdmxPointSize(int height)
    {
        if (!_tables.TryGetValue("VDMX", out var vdmx) || vdmx.Length < 6)
        {
            return 0;
        }

        int b = vdmx.Offset;
        int numRatios = U16(b + 4);
        int offsetTableStart = 6 + 4 * numRatios;
        int selectedRatio = -1;
        for (int i = 0; i < numRatios; i++)
        {
            int r = b + 6 + i * 4;
            int xRatio = _data[r + 1], yRatio1 = _data[r + 2], yRatio2 = _data[r + 3];
            if ((xRatio == 1 && yRatio1 <= 1 && yRatio2 >= 1) || (xRatio == 0 && yRatio1 == 0 && yRatio2 == 0))
            {
                selectedRatio = i;
                break;
            }
        }

        if (selectedRatio < 0)
        {
            return 0;
        }

        int groupOffset = U16(b + offsetTableStart + 2 * selectedRatio);
        int numRecords = U16(b + groupOffset);
        for (int i = 0; i < numRecords; i++)
        {
            int record = b + groupOffset + 4 + i * 6;
            int pointSize = U16(record);
            int yMax = S16(record + 2);
            int yMin = S16(record + 4);
            if (yMax + -yMin > height)
            {
                return 0;
            }

            if (yMax + -yMin == height)
            {
                return pointSize;
            }
        }

        return 0;
    }

    // find_unicode_charmap: a UCS-4 subtable (3/10 or 0/4, 0/6) first, else the last Unicode one
    private (int Offset, int Format) SelectCmap()
    {
        if (!_tables.TryGetValue("cmap", out var cmap) || cmap.Length < 4)
        {
            return (0, 0);
        }

        int count = U16(cmap.Offset + 2);
        var unicode = new List<(int Platform, int Encoding, int Offset, int Format)>();
        for (int i = 0; i < count; i++)
        {
            int record = cmap.Offset + 4 + i * 8;
            if (record + 8 > cmap.Offset + cmap.Length)
            {
                break;
            }

            int platform = U16(record), encoding = U16(record + 2);
            int offset = cmap.Offset + (int)U32(record + 4);
            if (offset + 2 > _data.Length)
            {
                continue;
            }

            int format = U16(offset);
            bool isUnicode = platform == 0 || (platform == 3 && (encoding == 1 || encoding == 10));
            if (isUnicode && (format == 4 || format == 12))
            {
                unicode.Add((platform, encoding, offset, format));
            }
        }

        for (int i = unicode.Count - 1; i >= 0; i--)
        {
            var u = unicode[i];
            if ((u.Platform == 3 && u.Encoding == 10) || (u.Platform == 0 && (u.Encoding == 4 || u.Encoding == 6)))
            {
                return (u.Offset, u.Format);
            }
        }

        return unicode.Count > 0 ? (unicode[^1].Offset, unicode[^1].Format) : (0, 0);
    }

    private int Cmap4(int c)
    {
        if (c > 0xFFFF)
        {
            return 0;
        }

        int t = _cmapOffset;
        int segCountX2 = U16(t + 6);
        int ends = t + 14;
        int starts = ends + segCountX2 + 2;
        int deltas = starts + segCountX2;
        int rangeOffsets = deltas + segCountX2;
        int lo = 0, hi = segCountX2 / 2 - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int end = U16(ends + mid * 2);
            int start = U16(starts + mid * 2);
            if (c > end)
            {
                lo = mid + 1;
            }
            else if (c < start)
            {
                hi = mid - 1;
            }
            else
            {
                int delta = S16(deltas + mid * 2);
                int rangeOffset = U16(rangeOffsets + mid * 2);
                if (rangeOffset == 0)
                {
                    return (c + delta) & 0xFFFF;
                }

                int address = rangeOffsets + mid * 2 + rangeOffset + (c - start) * 2;
                if (address + 2 > _data.Length)
                {
                    return 0;
                }

                int glyph = U16(address);
                return glyph == 0 ? 0 : (glyph + delta) & 0xFFFF;
            }
        }

        return 0;
    }

    private int Cmap12(int c)
    {
        int t = _cmapOffset;
        int groups = (int)U32(t + 12);
        int lo = 0, hi = groups - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int g = t + 16 + mid * 12;
            uint start = U32(g), end = U32(g + 4);
            if ((uint)c < start)
            {
                hi = mid - 1;
            }
            else if ((uint)c > end)
            {
                lo = mid + 1;
            }
            else
            {
                long glyph = U32(g + 8) + ((uint)c - start);
                return glyph > int.MaxValue ? 0 : (int)glyph;
            }
        }

        return 0;
    }

    private readonly record struct KernSubtable(int Offset, int Pairs, bool Sorted, bool Override);

    // tt_face_load_kern: version 0 tables, horizontal format 0 subtables only
    private KernSubtable[] ReadKern()
    {
        if (!_tables.TryGetValue("kern", out var kern) || kern.Length < 4 || U16(kern.Offset) != 0)
        {
            return [];
        }

        var result = new List<KernSubtable>();
        int limit = kern.Offset + kern.Length;
        int p = kern.Offset + 4;
        int numTables = U16(kern.Offset + 2);
        for (int n = 0; n < numTables && n < 32; n++)
        {
            if (p + 6 > limit)
            {
                break;
            }

            int length = U16(p + 2);
            int coverage = U16(p + 4);
            if (length <= 6 + 8)
            {
                break;
            }

            int next = Math.Min(p + length, limit);
            int q = p + 6;
            if ((coverage & ~8) == 0x0001 && q + 8 <= next)
            {
                int pairs = U16(q);
                q += 8;
                pairs = Math.Min(pairs, (next - q) / 6);
                bool sorted = true;
                for (int i = 1; i < pairs && sorted; i++)
                {
                    sorted = U32(q + i * 6) > U32(q + (i - 1) * 6);
                }

                if (pairs > 0)
                {
                    result.Add(new KernSubtable(q, pairs, sorted, (coverage & 8) != 0));
                }
            }

            p = next;
        }

        return [.. result];
    }

    // sfnt_load_face's family name: WWS family, then typographic, then the plain family
    private string ReadFamilyName()
    {
        if (HasOs2 && (FsSelection & 256) != 0)
        {
            return Name(16) ?? Name(1) ?? string.Empty;
        }

        return Name(21) ?? Name(16) ?? Name(1) ?? string.Empty;
    }

    // tt_face_get_name: Windows English first, then any Windows Unicode, Apple Unicode, Mac Roman
    private string? Name(int nameId)
    {
        if (!_tables.TryGetValue("name", out var name) || name.Length < 6)
        {
            return null;
        }

        int count = U16(name.Offset + 2);
        int storage = name.Offset + U16(name.Offset + 4);
        int found = -1, foundApple = -1, foundWin = -1, foundUnicode = -1;
        for (int i = 0; i < count; i++)
        {
            int r = name.Offset + 6 + i * 12;
            if (r + 12 > name.Offset + name.Length || U16(r + 6) != nameId || U16(r + 8) == 0)
            {
                continue;
            }

            int platform = U16(r), encoding = U16(r + 2), language = U16(r + 4);
            switch (platform)
            {
                case 0:
                    foundUnicode = i;
                    break;
                case 1:
                    if (language == 0 && encoding == 0)
                    {
                        foundApple = i;
                    }

                    break;
                case 3:
                    if (foundWin < 0 && (language & 0x3FF) == 0x009 && (encoding == 1 || encoding == 0 || encoding == 10))
                    {
                        foundWin = i;
                    }

                    if (language == 0x409 && (encoding == 1 || encoding == 0 || encoding == 10))
                    {
                        found = i;
                    }

                    break;
            }
        }

        bool utf16 = true;
        if (found < 0)
        {
            found = foundWin >= 0 ? foundWin : foundUnicode;
        }

        if (found < 0 && foundApple >= 0)
        {
            found = foundApple;
            utf16 = false;
        }

        if (found < 0)
        {
            return null;
        }

        int record = name.Offset + 6 + found * 12;
        int length = U16(record + 8);
        int offset = storage + U16(record + 10);
        if (offset + length > _data.Length)
        {
            return null;
        }

        var bytes = _data.AsSpan(offset, length);
        return utf16 ? Encoding.BigEndianUnicode.GetString(bytes) : Encoding.Latin1.GetString(bytes);
    }

    private int Require(string tag, int minimumLength)
    {
        if (!_tables.TryGetValue(tag, out var table) || table.Length < minimumLength)
        {
            throw new InvalidDataException($"Missing or short {tag} table");
        }

        return table.Offset;
    }

    private string Tag(int offset) => Encoding.Latin1.GetString(_data, offset, 4);

    private int U16(int offset) => BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(offset, 2));

    private short S16(int offset) => BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(offset, 2));

    private uint U32(int offset) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(offset, 4));
}
