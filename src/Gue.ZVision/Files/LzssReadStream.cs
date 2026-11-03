namespace Gue.ZVision.Files;

/// <summary>
/// The LZSS decompressor TGZ images are packed with, port of ScummVM's <c>LzssReadStream</c>
/// (<c>zvision/file/lzss_read_stream.cpp</c>): a 4 KB window that starts filled with spaces up to
/// its cursor at 0xFEE, a flag byte per eight items (a set bit is a literal), and back references
/// of 3 to 18 bytes with a 12-bit window offset.
/// </summary>
internal sealed class LzssReadStream
{
    private const int BlockSize = 0x1000;

    private readonly Stream _source;
    private readonly byte[] _window = new byte[BlockSize];
    private int _windowCursor = 0x0FEE;

    public LzssReadStream(Stream source)
    {
        _source = source;

        // all values up to the cursor start as 0x20, the rest as 0
        _window.AsSpan(0, _windowCursor).Fill(0x20);
    }

    /// <summary>Set once a read has run out of compressed data.</summary>
    public bool Eos { get; private set; }

    /// <summary>
    /// Fills <paramref name="destination"/> as far as the compressed data goes and returns how
    /// much it filled. A back reference that runs past the end of the destination is cut short,
    /// where ScummVM writes past it.
    /// </summary>
    public int Read(Span<byte> destination)
    {
        int read = DecompressBytes(destination);
        if (read < destination.Length)
        {
            Eos = true;
        }

        return read;
    }

    /// <summary>Decompresses a whole stream into a buffer of the size it should have.</summary>
    public static byte[] Decompress(Stream source, int decompressedSize)
    {
        var buffer = new byte[decompressedSize];
        new LzssReadStream(source).Read(buffer);
        return buffer;
    }

    private int DecompressBytes(Span<byte> destination)
    {
        int destinationCursor = 0;

        while (destinationCursor < destination.Length)
        {
            int flagbyte = _source.ReadByte();
            if (flagbyte < 0)
            {
                break;
            }

            int mask = 1;
            for (int i = 0; i < 8; ++i)
            {
                if ((flagbyte & mask) == mask)
                {
                    int data = _source.ReadByte();
                    if (data < 0)
                    {
                        return Math.Min(destinationCursor, destination.Length);
                    }

                    _window[_windowCursor] = (byte)data;
                    if (destinationCursor < destination.Length)
                    {
                        destination[destinationCursor] = (byte)data;
                    }

                    destinationCursor++;

                    // increment and wrap the window cursor
                    _windowCursor = (_windowCursor + 1) & 0xFFF;
                }
                else
                {
                    int low = _source.ReadByte();
                    if (low < 0)
                    {
                        return Math.Min(destinationCursor, destination.Length);
                    }

                    int high = _source.ReadByte();
                    if (high < 0)
                    {
                        return Math.Min(destinationCursor, destination.Length);
                    }

                    int length = (high & 0xF) + 2;
                    int offset = low | ((high & 0xF0) << 4);

                    for (int j = 0; j <= length; ++j)
                    {
                        byte temp = _window[(offset + j) & 0xFFF];
                        _window[_windowCursor] = temp;
                        if (destinationCursor < destination.Length)
                        {
                            destination[destinationCursor] = temp;
                        }

                        destinationCursor++;
                        _windowCursor = (_windowCursor + 1) & 0xFFF;
                    }
                }

                mask <<= 1;
            }
        }

        return Math.Min(destinationCursor, destination.Length);
    }
}
