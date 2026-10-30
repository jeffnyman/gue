namespace Gue.Audio;

/// <summary>
/// A FLAC decoder, written from the format specification (RFC 9639): the frame and subframe
/// headers, constant, verbatim, fixed and LPC subframes, Rice-coded residuals and the three
/// stereo decorrelation modes. Decodes as it is read, a frame at a time, and gives 16-bit samples
/// whatever the file's depth. Checksums are not verified.
/// </summary>
public sealed class FlacStream : SampleStream, IDisposable
{
    private readonly BitReader _bits;
    private readonly int _channels;
    private readonly int _bitsPerSample;
    private int[][] _decoded = [];
    private short[] _frame = [];
    private int _frameLength;
    private int _framePosition;
    private bool _ended;

    public FlacStream(Stream stream)
    {
        _bits = new BitReader(stream);
        if (_bits.ReadBits(32) != 0x664C6143) // "fLaC"
        {
            throw new InvalidDataException("Not a FLAC stream.");
        }

        bool last;
        do
        {
            last = _bits.ReadBits(1) == 1;
            int type = (int)_bits.ReadBits(7);
            int length = (int)_bits.ReadBits(24);
            if (type == 0)
            {
                // STREAMINFO: block sizes, frame sizes, then rate, channels, depth, total samples, MD5
                _bits.ReadBits(16);
                _bits.ReadBits(16);
                _bits.ReadBits(24);
                _bits.ReadBits(24);
                Rate = (int)_bits.ReadBits(20);
                _channels = (int)_bits.ReadBits(3) + 1;
                _bitsPerSample = (int)_bits.ReadBits(5) + 1;
                TotalSamples = ((long)_bits.ReadBits(4) << 32) | _bits.ReadBits(32);
                for (int i = 0; i < 16; i++)
                {
                    AudioMd5[i] = (byte)_bits.ReadBits(8);
                }
            }
            else
            {
                _bits.Skip(length);
            }
        }
        while (!last);

        if (Rate == 0 || _channels is < 1 or > 2)
        {
            throw new InvalidDataException("FLAC: no usable STREAMINFO (GUE plays mono and stereo only).");
        }
    }

    public override int Rate { get; }

    public override int Channels => _channels;

    /// <summary>Frames in the stream per channel, or 0 when the encoder did not say.</summary>
    public long TotalSamples { get; }

    /// <summary>The encoder's MD5 of the decoded audio (little-endian samples at the file's depth), for checking a decoder.</summary>
    public byte[] AudioMd5 { get; } = new byte[16];

    /// <summary>The file's sample depth; the decoder hands out 16 bits regardless.</summary>
    public int BitsPerSample => _bitsPerSample;

    public override int Read(Span<short> buffer)
    {
        int written = 0;
        while (written < buffer.Length)
        {
            if (_framePosition >= _frameLength)
            {
                if (_ended || !TryDecodeFrame())
                {
                    _ended = true;
                    break;
                }
            }

            int count = Math.Min(buffer.Length - written, _frameLength - _framePosition);
            _frame.AsSpan(_framePosition, count).CopyTo(buffer[written..]);
            _framePosition += count;
            written += count;
        }

        return written;
    }

    public void Dispose() => _bits.Dispose();

    /// <summary>A damaged or cut-off file ends the stream; this runs on the audio thread, where an exception has nowhere to go.</summary>
    private bool TryDecodeFrame()
    {
        try
        {
            return DecodeFrame();
        }
        catch (Exception e) when (e is EndOfStreamException or InvalidDataException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    private bool DecodeFrame()
    {
        if (!_bits.SeekSync())
        {
            return false;
        }

        // the 14 sync bits are read; reserved bit, blocking strategy
        _bits.ReadBits(2);
        int blockSizeCode = (int)_bits.ReadBits(4);
        int rateCode = (int)_bits.ReadBits(4);
        int channelAssignment = (int)_bits.ReadBits(4);
        int depthCode = (int)_bits.ReadBits(3);
        _bits.ReadBits(1);
        _bits.ReadUtf8Number();

        int blockSize = blockSizeCode switch
        {
            1 => 192,
            >= 2 and <= 5 => 576 << (blockSizeCode - 2),
            6 => (int)_bits.ReadBits(8) + 1,
            7 => (int)_bits.ReadBits(16) + 1,
            >= 8 => 256 << (blockSizeCode - 8),
            _ => throw new InvalidDataException("FLAC: reserved block size."),
        };

        if (rateCode == 12)
        {
            _bits.ReadBits(8);
        }
        else if (rateCode is 13 or 14)
        {
            _bits.ReadBits(16);
        }

        _bits.ReadBits(8); // CRC-8

        int depth = depthCode switch
        {
            0 => _bitsPerSample,
            1 => 8,
            2 => 12,
            4 => 16,
            5 => 20,
            6 => 24,
            7 => 32,
            _ => throw new InvalidDataException("FLAC: reserved sample size."),
        };

        int channels = channelAssignment < 8 ? channelAssignment + 1 : 2;
        if (_decoded.Length < channels || _decoded[0].Length < blockSize)
        {
            _decoded = new int[Math.Max(channels, 2)][];
            for (int c = 0; c < _decoded.Length; c++)
            {
                _decoded[c] = new int[blockSize];
            }
        }

        for (int c = 0; c < channels; c++)
        {
            // the side channel carries one more bit
            int subframeDepth = depth + ((channelAssignment == 8 && c == 1) || (channelAssignment == 9 && c == 0) || (channelAssignment == 10 && c == 1) ? 1 : 0);
            DecodeSubframe(_decoded[c].AsSpan(0, blockSize), subframeDepth);
        }

        _bits.AlignToByte();
        _bits.ReadBits(16); // CRC-16

        Decorrelate(channelAssignment, blockSize);

        int outChannels = Math.Min(channels, _channels);
        int needed = blockSize * _channels;
        if (_frame.Length < needed)
        {
            _frame = new short[needed];
        }

        int shift = depth - 16;
        for (int i = 0; i < blockSize; i++)
        {
            for (int c = 0; c < _channels; c++)
            {
                int sample = _decoded[Math.Min(c, outChannels - 1)][i];
                _frame[i * _channels + c] = (short)(shift >= 0 ? sample >> shift : sample << -shift);
            }
        }

        _frameLength = needed;
        _framePosition = 0;
        return true;
    }

    private void Decorrelate(int assignment, int blockSize)
    {
        var a = _decoded[0];
        var b = _decoded.Length > 1 ? _decoded[1] : _decoded[0];
        switch (assignment)
        {
            case 8: // left, side
                for (int i = 0; i < blockSize; i++)
                {
                    b[i] = a[i] - b[i];
                }

                break;
            case 9: // side, right
                for (int i = 0; i < blockSize; i++)
                {
                    a[i] += b[i];
                }

                break;
            case 10: // mid, side
                for (int i = 0; i < blockSize; i++)
                {
                    long side = b[i];
                    long mid = ((long)a[i] << 1) | (side & 1);
                    a[i] = (int)((mid + side) >> 1);
                    b[i] = (int)((mid - side) >> 1);
                }

                break;
        }
    }

    private void DecodeSubframe(Span<int> output, int depth)
    {
        _bits.ReadBits(1); // padding
        int type = (int)_bits.ReadBits(6);
        int wasted = 0;
        if (_bits.ReadBits(1) == 1)
        {
            wasted = _bits.ReadUnary() + 1;
            depth -= wasted;
        }

        if (type == 0)
        {
            output.Fill(_bits.ReadSigned(depth));
        }
        else if (type == 1)
        {
            for (int i = 0; i < output.Length; i++)
            {
                output[i] = _bits.ReadSigned(depth);
            }
        }
        else if (type is >= 8 and <= 12)
        {
            DecodeFixed(output, type - 8, depth);
        }
        else if (type >= 32)
        {
            DecodeLpc(output, type - 31, depth);
        }
        else
        {
            throw new InvalidDataException($"FLAC: reserved subframe type {type}.");
        }

        if (wasted > 0)
        {
            for (int i = 0; i < output.Length; i++)
            {
                output[i] <<= wasted;
            }
        }
    }

    private void DecodeFixed(Span<int> output, int order, int depth)
    {
        for (int i = 0; i < order; i++)
        {
            output[i] = _bits.ReadSigned(depth);
        }

        DecodeResidual(output, order);

        for (int i = order; i < output.Length; i++)
        {
            long prediction = order switch
            {
                0 => 0,
                1 => output[i - 1],
                2 => 2L * output[i - 1] - output[i - 2],
                3 => 3L * output[i - 1] - 3L * output[i - 2] + output[i - 3],
                _ => 4L * output[i - 1] - 6L * output[i - 2] + 4L * output[i - 3] - output[i - 4],
            };
            output[i] = (int)(output[i] + prediction);
        }
    }

    private void DecodeLpc(Span<int> output, int order, int depth)
    {
        for (int i = 0; i < order; i++)
        {
            output[i] = _bits.ReadSigned(depth);
        }

        int precision = (int)_bits.ReadBits(4) + 1;
        int shift = _bits.ReadSigned(5);
        Span<int> coefficients = stackalloc int[order];
        for (int i = 0; i < order; i++)
        {
            coefficients[i] = _bits.ReadSigned(precision);
        }

        DecodeResidual(output, order);

        for (int i = order; i < output.Length; i++)
        {
            long sum = 0;
            for (int j = 0; j < order; j++)
            {
                sum += (long)coefficients[j] * output[i - 1 - j];
            }

            output[i] = (int)(output[i] + (sum >> shift));
        }
    }

    /// <summary>Partitioned Rice residuals, written into the samples after the warm-up.</summary>
    private void DecodeResidual(Span<int> output, int order)
    {
        int method = (int)_bits.ReadBits(2);
        int parameterBits = method == 0 ? 4 : 5;
        int escape = method == 0 ? 15 : 31;
        int partitionOrder = (int)_bits.ReadBits(4);
        int partitions = 1 << partitionOrder;
        int partitionSize = output.Length >> partitionOrder;

        int index = order;
        for (int p = 0; p < partitions; p++)
        {
            int count = p == 0 ? partitionSize - order : partitionSize;
            int parameter = (int)_bits.ReadBits(parameterBits);
            if (parameter == escape)
            {
                int bits = (int)_bits.ReadBits(5);
                for (int i = 0; i < count; i++)
                {
                    output[index++] = bits == 0 ? 0 : _bits.ReadSigned(bits);
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    uint value = ((uint)_bits.ReadUnary() << parameter) | (parameter == 0 ? 0 : _bits.ReadBits(parameter));
                    output[index++] = (int)(value >> 1) ^ -(int)(value & 1);
                }
            }
        }
    }

    /// <summary>Reads most-significant bit first from a stream.</summary>
    private sealed class BitReader(Stream stream) : IDisposable
    {
        private readonly byte[] _buffer = new byte[8192];
        private int _length;
        private int _position;
        private ulong _cache;
        private int _cacheBits;

        public uint ReadBits(int count)
        {
            if (count == 0)
            {
                return 0;
            }

            while (_cacheBits < count)
            {
                _cache = (_cache << 8) | NextByte();
                _cacheBits += 8;
            }

            _cacheBits -= count;
            return (uint)((_cache >> _cacheBits) & ((1UL << count) - 1));
        }

        public int ReadSigned(int count)
        {
            if (count == 0)
            {
                return 0;
            }

            uint value = ReadBits(count);
            int shift = 32 - count;
            return (int)(value << shift) >> shift;
        }

        /// <summary>Counts zero bits up to the next one bit, which it consumes.</summary>
        public int ReadUnary()
        {
            int count = 0;
            while (true)
            {
                if (_cacheBits == 0)
                {
                    _cache = NextByte();
                    _cacheBits = 8;
                }

                // look at what is cached for a one bit
                ulong cached = _cache & ((1UL << _cacheBits) - 1);
                if (cached == 0)
                {
                    count += _cacheBits;
                    _cacheBits = 0;
                    continue;
                }

                int leading = System.Numerics.BitOperations.LeadingZeroCount(cached) - (64 - _cacheBits);
                count += leading;
                _cacheBits -= leading + 1;
                return count;
            }
        }

        public void AlignToByte() => _cacheBits -= _cacheBits % 8;

        public void Skip(int bytes)
        {
            AlignToByte();
            while (bytes-- > 0)
            {
                ReadBits(8);
            }
        }

        /// <summary>The UTF-8-like coded frame or sample number, which the decoder does not need.</summary>
        public void ReadUtf8Number()
        {
            uint first = ReadBits(8);
            int extra = 0;
            while ((first & (0x80 >> extra)) != 0 && extra < 7)
            {
                extra++;
            }

            for (int i = 1; i < extra; i++)
            {
                ReadBits(8);
            }
        }

        /// <summary>Finds the next frame: the 14-bit sync code 0x3FFE on a byte boundary. False at the end of the stream.</summary>
        public bool SeekSync()
        {
            AlignToByte();
            try
            {
                uint window = ReadBits(8);
                while (true)
                {
                    uint next = ReadBits(8);
                    if (window == 0xFF && (next & 0xFC) == 0xF8)
                    {
                        // give back the two bits after the sync code
                        _cacheBits += 2;
                        return true;
                    }

                    window = next;
                }
            }
            catch (EndOfStreamException)
            {
                return false;
            }
        }

        public void Dispose() => stream.Dispose();

        private byte NextByte()
        {
            if (_position >= _length)
            {
                _length = stream.Read(_buffer, 0, _buffer.Length);
                _position = 0;
                if (_length <= 0)
                {
                    throw new EndOfStreamException();
                }
            }

            return _buffer[_position++];
        }
    }
}
