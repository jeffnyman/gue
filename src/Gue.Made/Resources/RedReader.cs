using System.Buffers.Binary;
using System.Text;

namespace Gue.Made.Resources;

/// <summary>
/// Unpacks a file from a <c>.red</c> archive, the format the compressed CD releases ship
/// rtzcd.dat in. Port of ScummVM's <c>RedReader</c> (<c>made/redreader.cpp</c>).
/// </summary>
internal static class RedReader
{
    /// <summary>Returns the unpacked file, or null when the archive does not hold it.</summary>
    public static byte[]? Load(Stream red, string fileName)
    {
        Span<byte> header = stackalloc byte[39];
        while (red.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length)
        {
            // 8 unknown bytes, packed size, unpacked size, 10 unknown bytes, a 13-byte name, 2 unknown bytes
            uint compSize = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
            uint origSize = BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
            var nameBytes = header.Slice(26, 13);
            int end = nameBytes.IndexOf((byte)0);
            string name = Encoding.ASCII.GetString(end < 0 ? nameBytes : nameBytes[..end]);
            red.Seek(2, SeekOrigin.Current);

            if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
            {
                var output = new byte[origSize];
                new LzhDecompressor(red, compSize).Decompress(output);
                return output;
            }

            red.Seek(compSize, SeekOrigin.Current);
        }

        return null;
    }
}

/// <summary>
/// The LHA "-lh5-" style static Huffman decoder used inside <c>.red</c> archives, port of
/// ScummVM's <c>LzhDecompressor</c>. Only the decoding half is ported; ScummVM also carries the
/// encoder's tree builder, which decompression never calls.
/// </summary>
internal sealed class LzhDecompressor(Stream source, uint compSize)
{
    private const int BitBufSize = 16;
    private const int DicBit = 13;
    private const int DicSize = 1 << DicBit;
    private const int MaxMatch = 256;
    private const int Threshold = 3;
    private const int NC = 255 + MaxMatch + 2 - Threshold;
    private const int CBit = 9;
    private const int CodeBit = 16;
    private const int NP = DicBit + 1;
    private const int NT = CodeBit + 3;
    private const int PBit = 4;
    private const int TBit = 5;
    private const int NPT = NT;

    private readonly ushort[] _left = new ushort[2 * NC - 1];
    private readonly ushort[] _right = new ushort[2 * NC - 1];
    private readonly byte[] _cLen = new byte[NC];
    private readonly byte[] _ptLen = new byte[NPT];
    private readonly ushort[] _cTable = new ushort[4096];
    private readonly ushort[] _ptTable = new ushort[256];

    private uint _compSize = compSize;
    private uint _blockPos;
    private ushort _bitbuf;
    private uint _subbitbuf;
    private int _bitcount;
    private uint _blocksize;
    private int _decodeI;
    private int _decodeJ;

    public void Decompress(Span<byte> dest)
    {
        var buffer = new byte[DicSize];
        _blockPos = 0;

        // decode_start
        InitGetBits();
        _blocksize = 0;
        _decodeJ = 0;

        while (dest.Length > 0)
        {
            int size = Math.Min(DicSize, dest.Length);
            Decode(size, buffer);
            buffer.AsSpan(0, size).CopyTo(dest);
            dest = dest[size..];
        }
    }

    /// <summary>Every 0xFFE bytes the packed data has two bytes of something else.</summary>
    private byte ReadByte()
    {
        if (_blockPos == 0xFFE)
        {
            _blockPos = 0;
            source.Seek(2, SeekOrigin.Current);
        }

        int value = source.ReadByte();
        _blockPos++;
        return value < 0 ? (byte)0 : (byte)value;
    }

    private void FillBuf(int count)
    {
        _bitbuf = (ushort)(_bitbuf << count);
        while (count > _bitcount)
        {
            count -= _bitcount;
            _bitbuf |= (ushort)(_subbitbuf << count);
            if (_compSize != 0)
            {
                _compSize--;
                _subbitbuf = ReadByte();
            }
            else
            {
                _subbitbuf = 0;
            }

            _bitcount = 8;
        }

        _bitcount -= count;
        _bitbuf |= (ushort)(_subbitbuf >> _bitcount);
    }

    private int GetBits(int count)
    {
        int x = _bitbuf >> (BitBufSize - count);
        FillBuf(count);
        return x;
    }

    private void InitGetBits()
    {
        _bitbuf = 0;
        _subbitbuf = 0;
        _bitcount = 0;
        FillBuf(BitBufSize);
    }

    private void Decode(int count, byte[] buffer)
    {
        int r = 0;
        while (--_decodeJ >= 0)
        {
            buffer[r] = buffer[_decodeI];
            _decodeI = (_decodeI + 1) & (DicSize - 1);
            if (++r == count)
            {
                return;
            }
        }

        while (true)
        {
            int c = DecodeC();
            if (c <= 255)
            {
                buffer[r] = (byte)c;
                if (++r == count)
                {
                    return;
                }
            }
            else
            {
                _decodeJ = c - (255 + 1 - Threshold);
                _decodeI = (r - DecodeP() - 1) & (DicSize - 1);
                while (--_decodeJ >= 0)
                {
                    buffer[r] = buffer[_decodeI];
                    _decodeI = (_decodeI + 1) & (DicSize - 1);
                    if (++r == count)
                    {
                        return;
                    }
                }
            }
        }
    }

    private void ReadPtLen(int nn, int nbit, int iSpecial)
    {
        int v = GetBits(nbit);
        if (v == 0)
        {
            int c = GetBits(nbit);
            Array.Clear(_ptLen, 0, nn);
            Array.Fill(_ptTable, (ushort)c);
            return;
        }

        int i = 0;
        while (i < v)
        {
            int c = _bitbuf >> (BitBufSize - 3);
            if (c == 7)
            {
                uint mask = 1U << (BitBufSize - 1 - 3);
                while ((mask & _bitbuf) != 0)
                {
                    mask >>= 1;
                    c++;
                }
            }

            FillBuf(c < 7 ? 3 : c - 3);
            _ptLen[i++] = (byte)c;
            if (i == iSpecial)
            {
                c = GetBits(2);
                while (--c >= 0)
                {
                    _ptLen[i++] = 0;
                }
            }
        }

        while (i < nn)
        {
            _ptLen[i++] = 0;
        }

        MakeTable(nn, _ptLen, 8, _ptTable);
    }

    private void ReadCLen()
    {
        int v = GetBits(CBit);
        if (v == 0)
        {
            int c = GetBits(CBit);
            Array.Clear(_cLen);
            Array.Fill(_cTable, (ushort)c);
            return;
        }

        int i = 0;
        while (i < v)
        {
            int c = _ptTable[_bitbuf >> (BitBufSize - 8)];
            if (c >= NT)
            {
                uint mask = 1U << (BitBufSize - 1 - 8);
                do
                {
                    c = (_bitbuf & mask) != 0 ? _right[c] : _left[c];
                    mask >>= 1;
                }
                while (c >= NT);
            }

            FillBuf(_ptLen[c]);
            if (c <= 2)
            {
                c = c switch
                {
                    0 => 1,
                    1 => GetBits(4) + 3,
                    _ => GetBits(CBit) + 20,
                };
                while (--c >= 0)
                {
                    _cLen[i++] = 0;
                }
            }
            else
            {
                _cLen[i++] = (byte)(c - 2);
            }
        }

        while (i < NC)
        {
            _cLen[i++] = 0;
        }

        MakeTable(NC, _cLen, 12, _cTable);
    }

    private int DecodeC()
    {
        if (_blocksize == 0)
        {
            _blocksize = (uint)GetBits(16);
            ReadPtLen(NT, TBit, 3);
            ReadCLen();
            ReadPtLen(NP, PBit, -1);
        }

        _blocksize--;
        int j = _cTable[_bitbuf >> (BitBufSize - 12)];
        if (j >= NC)
        {
            uint mask = 1U << (BitBufSize - 1 - 12);
            do
            {
                j = (_bitbuf & mask) != 0 ? _right[j] : _left[j];
                mask >>= 1;
            }
            while (j >= NC);
        }

        FillBuf(_cLen[j]);
        return j;
    }

    private int DecodeP()
    {
        int j = _ptTable[_bitbuf >> (BitBufSize - 8)];
        if (j >= NP)
        {
            uint mask = 1U << (BitBufSize - 1 - 8);
            do
            {
                j = (_bitbuf & mask) != 0 ? _right[j] : _left[j];
                mask >>= 1;
            }
            while (j >= NP);
        }

        FillBuf(_ptLen[j]);
        if (j != 0)
        {
            j = (1 << (j - 1)) + GetBits(j - 1);
        }

        return j;
    }

    private void MakeTable(int nchar, byte[] bitlen, int tablebits, ushort[] table)
    {
        Span<ushort> count = stackalloc ushort[17];
        Span<ushort> weight = stackalloc ushort[17];
        Span<ushort> start = stackalloc ushort[18];

        for (int i = 0; i < nchar; i++)
        {
            count[bitlen[i]]++;
        }

        start[1] = 0;
        for (int i = 1; i <= 16; i++)
        {
            start[i + 1] = (ushort)(start[i] + (count[i] << (16 - i)));
        }

        if (start[17] != 0) // (ushort)(1 << 16)
        {
            throw new InvalidDataException("LzhDecompressor: bad table.");
        }

        int jutbits = 16 - tablebits;
        int k;
        {
            int i = 1;
            for (; i <= tablebits; i++)
            {
                start[i] = (ushort)(start[i] >> jutbits);
                weight[i] = (ushort)(1U << (tablebits - i));
            }

            for (; i <= 16; i++)
            {
                weight[i] = (ushort)(1U << (16 - i));
            }
        }

        int fill = start[tablebits + 1] >> jutbits;
        if (fill != 0) // (ushort)(1 << 16)
        {
            k = 1 << tablebits;
            while (fill != k)
            {
                table[fill++] = 0;
            }
        }

        int avail = nchar;
        uint mask = 1U << (15 - tablebits);
        for (int ch = 0; ch < nchar; ch++)
        {
            int len = bitlen[ch];
            if (len == 0)
            {
                continue;
            }

            int nextcode = start[len] + weight[len];
            if (len <= tablebits)
            {
                for (int i = start[len]; i < nextcode; i++)
                {
                    table[i] = (ushort)ch;
                }
            }
            else
            {
                // walk (and grow) the overflow tree; "p" is a reference into table, _left or _right
                k = start[len];
                ushort[] array = table;
                int index = k >> jutbits;
                for (int i = len - tablebits; i != 0; i--)
                {
                    if (array[index] == 0)
                    {
                        _right[avail] = _left[avail] = 0;
                        array[index] = (ushort)avail++;
                    }

                    int node = array[index];
                    array = (k & mask) != 0 ? _right : _left;
                    index = node;
                    k <<= 1;
                }

                array[index] = (ushort)ch;
            }

            start[len] = (ushort)nextcode;
        }
    }
}
