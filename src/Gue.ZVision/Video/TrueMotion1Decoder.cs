using System.Buffers.Binary;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Video;

/// <summary>
/// Duck TrueMotion 1, the video codec of the games' AVI movies and animations: port of ScummVM's
/// <c>Image::TrueMotion1Decoder</c> (<c>image/codecs/truemotion1.cpp</c>, after FFmpeg's). Each
/// frame starts with a scrambled header; key frames give every 4x4 block, inter frames have a
/// change bit per block and leave the unchanged ones as they were, so the decoder keeps the frame
/// from one call to the next. Pixels are predicted from the one above and a running sum along
/// the row, two at a time as a pixel pair, in RGB 565 as ScummVM decodes them; the frame is then
/// given in the games' RGB 555.
/// </summary>
/// <remarks>
/// Where ScummVM stops with <c>error</c> (a bad header, a sprite or interpolated frame, an
/// unknown vector table, including table 0, where ScummVM reads before its table list) the frame
/// is not decoded and null is given; an index stream that runs out ends the frame's decoding
/// there, the rest keeping what it had. Bytes read past the end of the frame are zero. ScummVM
/// makes its surface for the first frame's size and keeps it; here a frame of another size gets
/// a new, black one. Rows are kept as whole 4x4 blocks wide, so a width that is not a multiple
/// of 4 decodes its last block off the picture instead of into the next row.
/// </remarks>
internal sealed partial class TrueMotion1Decoder
{
    // the frame flags
    private const int FlagSprite = 1 << 5;
    private const int FlagKeyframe = 1 << 4;
    private const int FlagInterframe = 1 << 3;

    private static readonly CompressionType[] CompressionTypes =
    [
        new(Algorithm.Nop, 0, BlockType.Block2x2),

        new(Algorithm.Rgb16V, 4, BlockType.Block4x4),
        new(Algorithm.Rgb16H, 4, BlockType.Block4x4),
        new(Algorithm.Rgb16V, 4, BlockType.Block4x2),
        new(Algorithm.Rgb16H, 4, BlockType.Block4x2),

        new(Algorithm.Rgb16V, 2, BlockType.Block2x4),
        new(Algorithm.Rgb16H, 2, BlockType.Block2x4),
        new(Algorithm.Rgb16V, 2, BlockType.Block2x2),
        new(Algorithm.Rgb16H, 2, BlockType.Block2x2),

        new(Algorithm.Nop, 4, BlockType.Block4x4),
        new(Algorithm.Rgb24H, 4, BlockType.Block4x4),
        new(Algorithm.Nop, 4, BlockType.Block4x2),
        new(Algorithm.Rgb24H, 4, BlockType.Block4x2),

        new(Algorithm.Nop, 2, BlockType.Block2x4),
        new(Algorithm.Rgb24H, 2, BlockType.Block2x4),
        new(Algorithm.Nop, 2, BlockType.Block2x2),
        new(Algorithm.Rgb24H, 2, BlockType.Block2x2),
    ];

    private readonly PredictorTableEntry[] _yPredictorTable = new PredictorTableEntry[1024];
    private readonly PredictorTableEntry[] _cPredictorTable = new PredictorTableEntry[1024];
    private readonly short[] _ydt = new short[8];
    private readonly short[] _cdt = new short[8];
    private int _lastDeltaset = -1;
    private int _lastVectable = -1;

    // the frame in RGB 565 as pixel pairs, the left pixel in the low half; a vertical predictor
    // for each pair in a row; and the frame as given
    private uint[] _pixelPairs = [];
    private uint[] _vertPred = [];
    private int _pairsPerRow;
    private Surface555? _surface;

    // the frame being decoded: the header's settings and where its parts are
    private byte[] _buf = [];
    private int _width;
    private int _height;
    private int _compression;
    private int _flags;
    private int _blockWidth;
    private BlockType _blockType;
    private int _mbChangeBitsRowSize;
    private int _mbChangeBits;
    private int _indexStream;

    // where decode16 is: the index stream, the predictor entry, the running sum along the row
    // and the pair being written
    private int _indexStreamIndex;
    private int _index;
    private uint _horizPred;
    private int _currentPixelPair;
    private int _currentVertPred;

    private enum Algorithm
    {
        Nop,
        Rgb16V,
        Rgb16H,
        Rgb24H,
    }

    // the block sizes that can occupy a 4x4 block
    private enum BlockType
    {
        Block2x2,
        Block2x4,
        Block4x2,
        Block4x4,
    }

    /// <summary>
    /// decodeFrame: the frame after this one's changes, or null when it has no 16-bit picture to
    /// give (a header ScummVM rejects, a frame that keeps the last one, or a 24-bit frame, which
    /// ScummVM does not handle either). The surface is the decoder's own, the same one each call
    /// until the frame's size changes, and is overwritten by the next call.
    /// </summary>
    public Surface555? DecodeFrame(ReadOnlySpan<byte> frame)
    {
        if (!DecodeHeader(frame))
        {
            return null;
        }

        var algorithm = CompressionTypes[_compression].Algorithm;
        if (algorithm == Algorithm.Nop)
        {
            return null;
        }

        // ScummVM warns "Unhandled TrueMotion1 24bpp frame"
        if (algorithm == Algorithm.Rgb24H)
        {
            return null;
        }

        Decode16();
        ConvertTo555();
        return _surface;
    }

    private void SelectDeltaTables(int deltaTableIndex)
    {
        if (deltaTableIndex > 3)
        {
            return;
        }

        for (int i = 0; i < 8; i++)
        {
            _ydt[i] = Ydts[deltaTableIndex][i];
            _cdt[i] = Cdts[deltaTableIndex][i];

            // Y skinny deltas need to be halved for some reason; drop the lsb before dividing by
            // 2, so a negative one rounds down (-3/2 = -2, not -1)
            _ydt[i] = (short)((_ydt[i] & ~1) / 2);
        }
    }

    // the pair as ScummVM has it on a little-endian machine (on a big-endian one it swaps the
    // halves so the left pixel is still the first): the left pixel's Y delta in the low half,
    // added to blue, twice to green and to red
    private int MakeYdt16Entry(int p1, int p2)
    {
        int lo = _ydt[p1];
        lo += (lo << 6) + (lo << 11);
        int hi = _ydt[p2];
        hi += (hi << 6) + (hi << 11);
        return lo + (hi << 16);
    }

    // the same blue and red deltas for both pixels
    private int MakeCdt16Entry(int p1, int p2)
    {
        int b = _cdt[p2];
        int r = _cdt[p1] << 11;
        int lo = b + r;
        return lo + (lo << 16);
    }

    private void GenVectorTable16(ReadOnlySpan<byte> selVectorTable)
    {
        Array.Clear(_yPredictorTable);
        Array.Clear(_cPredictorTable);

        int pos = 0;
        for (int i = 0; i < 1024; i += 4)
        {
            int len = selVectorTable[pos++] / 2;
            for (int j = 0; j < len; j++)
            {
                byte deltaPair = selVectorTable[pos++];
                _yPredictorTable[i + j].Color = (uint)MakeYdt16Entry(deltaPair >> 4, deltaPair & 0xF);
                _cPredictorTable[i + j].Color = (uint)MakeCdt16Entry(deltaPair >> 4, deltaPair & 0xF);
            }

            _yPredictorTable[i + (len - 1)].GetNextIndex = true;
            _cPredictorTable[i + (len - 1)].GetNextIndex = true;
        }
    }

    /// <summary>decodeHeader: false where ScummVM stops with an error.</summary>
    private bool DecodeHeader(ReadOnlySpan<byte> frame)
    {
        _buf = frame.ToArray();
        if (_buf.Length == 0 || _buf[0] < 0x10)
        {
            // "Invalid TrueMotion1 header size"
            return false;
        }

        int headerSize = ((_buf[0] >> 5) | (_buf[0] << 3)) & 0x7F;

        // unscramble the header bytes with a XOR operation
        var headerBuffer = new byte[128];
        for (int i = 1; i < headerSize; i++)
        {
            headerBuffer[i - 1] = (byte)(BufByte(i) ^ BufByte(i + 1));
        }

        var header = new Header(
            Compression: headerBuffer[0],
            Deltaset: headerBuffer[1],
            Vectable: headerBuffer[2],
            Ysize: BinaryPrimitives.ReadUInt16LittleEndian(headerBuffer.AsSpan(3)),
            Xsize: BinaryPrimitives.ReadUInt16LittleEndian(headerBuffer.AsSpan(5)),
            Version: headerBuffer[9],
            HeaderType: headerBuffer[10],
            Flags: headerBuffer[11]);

        int flags;
        if (header.Version >= 2)
        {
            if (header.HeaderType > 3)
            {
                // "Invalid header type"
                return false;
            }
            else if (header.HeaderType is 2 or 3)
            {
                flags = header.Flags;
                if ((flags & FlagInterframe) == 0)
                {
                    flags |= FlagKeyframe;
                }
            }
            else
            {
                flags = FlagKeyframe;
            }
        }
        else
        {
            flags = FlagKeyframe;
        }

        // sprite and interpolated frames are not supported, nor are compression types past 16
        if ((flags & FlagSprite) != 0
            || (header.HeaderType < 2 && header.Xsize < 213 && header.Ysize >= 176)
            || header.Compression >= 17)
        {
            return false;
        }

        // ScummVM reads tables[-1] for vector table 0; here it is an unknown vector table
        ReadOnlySpan<byte> selVectorTable;
        if ((header.Compression & 1) != 0 && header.HeaderType != 0)
        {
            selVectorTable = VectorTable(1);
        }
        else if (header.Vectable is >= 1 and < 4)
        {
            selVectorTable = VectorTable(header.Vectable);
        }
        else
        {
            // "Invalid vector table id"
            return false;
        }

        // the vertical predictors and the surface are made for the first frame's size; ScummVM
        // keeps them at that size, here they are made again (black) when the size changes
        if (_surface is null || _surface.Width != header.Xsize || _surface.Height != header.Ysize)
        {
            // a pair for every two pixels of a row of whole 4x4 blocks, as the decoding writes them
            _pairsPerRow = ((header.Xsize + 3) >> 2) * 2;
            _vertPred = new uint[_pairsPerRow];
            _pixelPairs = new uint[_pairsPerRow * header.Ysize];
            _surface = new Surface555(header.Xsize, header.Ysize);
        }

        _width = header.Xsize;
        _height = header.Ysize;
        _flags = flags;
        _compression = header.Compression;

        // there is 1 change bit per 4 pixels, so each change byte represents 32 pixels; divide
        // the width by 4 to obtain the number of change bits and then round up to the nearest byte
        _mbChangeBitsRowSize = ((header.Xsize >> 2) + 7) >> 3;

        if (header.Deltaset != _lastDeltaset || header.Vectable != _lastVectable)
        {
            SelectDeltaTables(header.Deltaset);
            GenVectorTable16(selVectorTable);
        }

        // where the other key data chunks are: no change bits for a key frame, only index bytes;
        // otherwise one change bit per 4x4 block before them
        _mbChangeBits = headerSize;
        _indexStream = (_flags & FlagKeyframe) != 0
            ? _mbChangeBits
            : _mbChangeBits + _mbChangeBitsRowSize * (header.Ysize >> 2);

        _lastDeltaset = header.Deltaset;
        _lastVectable = header.Vectable;
        _blockWidth = CompressionTypes[header.Compression].BlockWidth;
        _blockType = CompressionTypes[header.Compression].BlockType;
        return true;
    }

    private byte BufByte(int pos) => pos < _buf.Length ? _buf[pos] : (byte)0;

    /// <summary>GET_NEXT_INDEX: false when the index stream has run out, where ScummVM stops with an error.</summary>
    private bool GetNextIndex()
    {
        if (_indexStreamIndex >= _buf.Length)
        {
            return false;
        }

        _index = _buf[_indexStreamIndex++] * 4;
        return true;
    }

    /// <summary>
    /// APPLY_C_PREDICTOR and APPLY_Y_PREDICTOR: the entry's deltas onto the running sum. At the
    /// last entry of a group the next index is read; index 0 there is an escape, the entry after it
    /// counting five times.
    /// </summary>
    private bool ApplyPredictor(PredictorTableEntry[] table)
    {
        _horizPred += table[_index].Color;
        if (!table[_index].GetNextIndex)
        {
            _index++;
            return true;
        }

        if (!GetNextIndex())
        {
            return false;
        }

        if (_index == 0)
        {
            if (!GetNextIndex())
            {
                return false;
            }

            _horizPred += table[_index].Color * 5;
            if (table[_index].GetNextIndex)
            {
                return GetNextIndex();
            }

            _index++;
        }

        return true;
    }

    /// <summary>OUTPUT_PIXEL_PAIR: the pair above plus the running sum, which becomes the next row's above.</summary>
    private void OutputPixelPair()
    {
        _pixelPairs[_currentPixelPair] = _vertPred[_currentVertPred] + _horizPred;
        _vertPred[_currentVertPred++] = _pixelPairs[_currentPixelPair++];
    }

    // a C predictor then a Y one, and the pair
    private bool ColorLumaPair()
    {
        if (!ApplyPredictor(_cPredictorTable) || !ApplyPredictor(_yPredictorTable))
        {
            return false;
        }

        OutputPixelPair();
        return true;
    }

    // a Y predictor and the pair
    private bool LumaPair()
    {
        if (!ApplyPredictor(_yPredictorTable))
        {
            return false;
        }

        OutputPixelPair();
        return true;
    }

    private void Decode16()
    {
        bool keyframe = (_flags & FlagKeyframe) != 0;
        _indexStreamIndex = _indexStream;

        // clean out the line buffer
        Array.Clear(_vertPred);

        if (!GetNextIndex())
        {
            return;
        }

        for (int y = 0; y < _height; y++)
        {
            // re-init variables for the next line iteration
            _horizPred = 0;
            _currentPixelPair = y * _pairsPerRow;
            _currentVertPred = 0;
            int mbChangeIndex = _mbChangeBits;
            byte mbChangeByte = BufByte(mbChangeIndex++);
            byte mbChangeByteMask = 1;

            for (int pixelsLeft = _width; pixelsLeft > 0; pixelsLeft -= 4)
            {
                if (keyframe || (mbChangeByte & mbChangeByteMask) == 0)
                {
                    bool decoded = (y & 3) switch
                    {
                        // if the block width is 2, C-Y-C-Y; else C-Y-Y
                        0 => _blockWidth == 2 ? ColorLumaPair() && ColorLumaPair() : ColorLumaPair() && LumaPair(),

                        // C-Y-C-Y, C-Y-Y or Y-Y depending on the block type
                        2 => _blockType switch
                        {
                            BlockType.Block2x2 => ColorLumaPair() && ColorLumaPair(),
                            BlockType.Block4x2 => ColorLumaPair() && LumaPair(),
                            _ => LumaPair() && LumaPair(),
                        },

                        // always 2 Y predictors on rows 1 and 3
                        _ => LumaPair() && LumaPair(),
                    };
                    if (!decoded)
                    {
                        return;
                    }
                }
                else
                {
                    // skip (copy) four pixels, but reassign the horizontal predictor
                    _vertPred[_currentVertPred++] = _pixelPairs[_currentPixelPair++];
                    _horizPred = _pixelPairs[_currentPixelPair] - _vertPred[_currentVertPred];
                    _vertPred[_currentVertPred++] = _pixelPairs[_currentPixelPair++];
                }

                if (!keyframe)
                {
                    mbChangeByteMask <<= 1;

                    // next byte
                    if (mbChangeByteMask == 0)
                    {
                        mbChangeByte = BufByte(mbChangeIndex++);
                        mbChangeByteMask = 1;
                    }
                }
            }

            // next change row
            if (((y + 1) & 3) == 0)
            {
                _mbChangeBits += _mbChangeBitsRowSize;
            }
        }
    }

    /// <summary>convertTo the games' 555: green loses its lowest bit.</summary>
    private void ConvertTo555()
    {
        var surface = _surface!;
        for (int y = 0; y < _height; y++)
        {
            var pairs = _pixelPairs.AsSpan(y * _pairsPerRow, _pairsPerRow);
            var row = surface.Row(y);
            for (int x = 0; x < _width; x++)
            {
                uint pair = pairs[x >> 1];
                int color = (int)((x & 1) == 0 ? pair & 0xFFFF : pair >> 16);
                row[x] = (ushort)(((color >> 11) << 10) | (((color >> 6) & 0x1F) << 5) | (color & 0x1F));
            }
        }
    }

    private struct PredictorTableEntry
    {
        public uint Color;
        public bool GetNextIndex;
    }

    // the algorithm, the block's width (ScummVM's blockWidth) and its type; ScummVM's blockHeight
    // is not used in decoding and is left out
    private readonly record struct CompressionType(Algorithm Algorithm, int BlockWidth, BlockType BlockType);

    private readonly record struct Header(
        byte Compression, byte Deltaset, byte Vectable, ushort Ysize, ushort Xsize, byte Version, byte HeaderType, byte Flags);
}
