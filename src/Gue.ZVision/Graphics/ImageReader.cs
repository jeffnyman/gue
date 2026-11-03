using System.Buffers.Binary;
using Gue.ZVision.Files;

namespace Gue.ZVision.Graphics;

/// <summary>
/// The games' images, port of ScummVM's <c>RenderManager::readImageToSurface</c>: TGZ (a small
/// header, then RGB 555 pixels packed with LZSS) or plain TGA, both in RGB 555. Panoramas are
/// stored transposed and come out the right way round when asked.
/// </summary>
internal static class ImageReader
{
    private const uint TgzTag = 0x54475A00; // "TGZ\0"

    /// <summary>The image, or null when the file is not there or not an image the games use.</summary>
    public static Surface555? Read(GameFiles files, string fileName, bool transposed)
    {
        if (!files.Exists(fileName))
        {
            return null;
        }

        return Decode(files.ReadAllBytes(fileName), transposed);
    }

    public static Surface555? Decode(byte[] data, bool transposed)
    {
        if (data.Length < 4)
        {
            return null;
        }

        ushort[] buffer;
        int width;
        int height;
        if (BinaryPrimitives.ReadUInt32BigEndian(data) == TgzTag)
        {
            if (data.Length < 16)
            {
                return null;
            }

            int decompressedSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) / 2;
            width = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8));
            height = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12));
            var bytes = LzssReadStream.Decompress(new MemoryStream(data, 16, data.Length - 16), Math.Max(decompressedSize, width * height) * 2);
            buffer = new ushort[bytes.Length / 2];
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * 2));
            }
        }
        else if (DecodeTga(data) is { } tga)
        {
            (buffer, width, height) = tga;
        }
        else
        {
            return null;
        }

        // the image is stored on its side: width and height swap, and the pixels are read down the columns
        if (transposed)
        {
            (width, height) = (height, width);
        }

        var destination = new Surface555(width, height);
        if (transposed)
        {
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    destination.Data[y * width + x] = buffer[x * height + y];
                }
            }
        }
        else
        {
            buffer.AsSpan(0, Math.Min(buffer.Length, width * height)).CopyTo(destination.Data);
        }

        return destination;
    }

    /// <summary>
    /// The TGA files the games have: uncompressed true colour, 16-bit RGB 555 or (one Grand
    /// Inquisitor image) 24-bit BGR, stored bottom up unless the descriptor says otherwise.
    /// ScummVM's TGA decoder hands the engine its 24-bit pixels as if they were 16-bit; here they
    /// are converted.
    /// </summary>
    private static (ushort[] Pixels, int Width, int Height)? DecodeTga(byte[] data)
    {
        if (data.Length < 18)
        {
            return null;
        }

        int idLength = data[0];
        int colorMapType = data[1];
        int imageType = data[2];
        int colorMapLength = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(5));
        int colorMapEntrySize = data[7];
        int width = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(12));
        int height = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(14));
        int depth = data[16];
        bool originTop = (data[17] & 0x20) != 0;
        if (imageType != 2 || depth is not (16 or 24 or 32))
        {
            return null;
        }

        int pos = 18 + idLength + (colorMapType == 1 ? colorMapLength * ((colorMapEntrySize + 7) / 8) : 0);
        int bytesPerPixel = depth / 8;
        var pixels = new ushort[width * height];
        for (int row = 0; row < height; row++)
        {
            int y = originTop ? row : height - 1 - row;
            for (int x = 0; x < width; x++, pos += bytesPerPixel)
            {
                if (pos + bytesPerPixel > data.Length)
                {
                    return (pixels, width, height);
                }

                pixels[y * width + x] = depth == 16
                    ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos))
                    : Surface555.FromRgb(data[pos + 2], data[pos + 1], data[pos]);
            }
        }

        return (pixels, width, height);
    }
}
