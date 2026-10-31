using System.Buffers.Binary;

namespace Gue.Core.Graphics;

/// <summary>
/// A picture for the window's title bar and the taskbar: one image of a Windows icon file, its
/// pixels 0xAARRGGBB, rows top down.
/// </summary>
public sealed record WindowIcon(int Width, int Height, uint[] Argb)
{
    /// <summary>
    /// The largest image in an icon file, the deepest when two are the same size; null if the file
    /// is not an icon or holds no image this can read.
    /// </summary>
    /// <remarks>
    /// The images read are the bitmaps icons have always held, at 1, 4, 8, 24 or 32 bits a pixel,
    /// each with the mask that marks its transparent pixels. An image stored as a PNG, as the
    /// largest in newer icons are, is passed over.
    /// </remarks>
    public static WindowIcon? Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(file) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(file[2..]) != 1)
        {
            return null;
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(file[4..]);
        WindowIcon? best = null;
        int bestDepth = 0;
        for (int i = 0; i < count && 6 + ((i + 1) * 16) <= file.Length; i++)
        {
            var entry = file.Slice(6 + (i * 16), 16);
            int size = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
            int offset = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
            if (size <= 0 || offset < 0 || offset > file.Length - size)
            {
                continue;
            }

            if (ReadBitmap(file.Slice(offset, size)) is not { } image)
            {
                continue;
            }

            int depth = BinaryPrimitives.ReadUInt16LittleEndian(file[(offset + 14)..]);
            if (best is null || image.Width > best.Width || (image.Width == best.Width && depth > bestDepth))
            {
                best = image;
                bestDepth = depth;
            }
        }

        return best;
    }

    /// <summary>An icon's bitmap: a BITMAPINFOHEADER of twice the height, the colors, then the mask.</summary>
    private static WindowIcon? ReadBitmap(ReadOnlySpan<byte> data)
    {
        if (data.Length < 40)
        {
            return null;
        }

        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(data);
        int width = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        int height = BinaryPrimitives.ReadInt32LittleEndian(data[8..]) / 2;
        int depth = BinaryPrimitives.ReadUInt16LittleEndian(data[14..]);
        int compression = BinaryPrimitives.ReadInt32LittleEndian(data[16..]);
        int used = BinaryPrimitives.ReadInt32LittleEndian(data[32..]);
        if (headerSize < 40 || width is <= 0 or > 256 || height is <= 0 or > 256 || compression != 0 || depth is not (1 or 4 or 8 or 24 or 32))
        {
            return null;
        }

        int colors = depth <= 8 ? (used is > 0 and <= 256 ? used : 1 << depth) : 0;
        int stride = ((width * depth) + 31) / 32 * 4;
        int maskStride = (width + 31) / 32 * 4;
        int pixelsAt = headerSize + (colors * 4);
        int maskAt = pixelsAt + (stride * height);
        if (maskAt > data.Length)
        {
            return null;
        }

        var palette = data.Slice(headerSize, colors * 4);
        bool hasMask = maskAt + (maskStride * height) <= data.Length;
        var argb = new uint[width * height];
        bool anyAlpha = false;
        for (int y = 0; y < height; y++)
        {
            // the rows are stored bottom up
            var row = data.Slice(pixelsAt + ((height - 1 - y) * stride), stride);
            for (int x = 0; x < width; x++)
            {
                uint pixel;
                if (depth == 32)
                {
                    pixel = BinaryPrimitives.ReadUInt32LittleEndian(row[(x * 4)..]);
                    anyAlpha |= pixel >> 24 != 0;
                }
                else if (depth == 24)
                {
                    pixel = 0xFF000000 | ((uint)row[(x * 3) + 2] << 16) | ((uint)row[(x * 3) + 1] << 8) | row[x * 3];
                }
                else
                {
                    int bit = x * depth;
                    int index = (row[bit / 8] >> (8 - depth - (bit % 8))) & ((1 << depth) - 1);
                    pixel = index < colors
                        ? 0xFF000000 | ((uint)palette[(index * 4) + 2] << 16) | ((uint)palette[(index * 4) + 1] << 8) | palette[index * 4]
                        : 0xFF000000;
                }

                argb[(y * width) + x] = pixel;
            }
        }

        // the mask marks what is transparent, unless 32-bit pixels carry their own alpha
        if (hasMask && !anyAlpha)
        {
            for (int y = 0; y < height; y++)
            {
                var mask = data.Slice(maskAt + ((height - 1 - y) * maskStride), maskStride);
                for (int x = 0; x < width; x++)
                {
                    ref uint pixel = ref argb[(y * width) + x];
                    pixel = (mask[x / 8] & (0x80 >> (x % 8))) != 0 ? 0 : pixel | 0xFF000000;
                }
            }
        }
        else if (!anyAlpha)
        {
            for (int i = 0; i < argb.Length; i++)
            {
                argb[i] |= 0xFF000000;
            }
        }

        return new WindowIcon(width, height, argb);
    }
}
