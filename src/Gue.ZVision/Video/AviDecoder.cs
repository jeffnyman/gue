using System.Buffers.Binary;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Video;

/// <summary>
/// The games' AVI animations (ScummVM's <c>ZorkAVIDecoder</c> on <c>Video::AVIDecoder</c>), for
/// now only as far as their headers go: the frame count from the main header, the rate and the
/// picture's size from the video stream's. The frames come and go on time but have no pictures
/// until stage Z5 decodes them, so what the scripts and controls see of an animation's progress
/// is as in ScummVM.
/// </summary>
public sealed class AviDecoder(Func<uint> millis) : VideoDecoder(millis)
{
    /// <summary>loadStream: false (with nothing loaded) when the data is not an AVI with a video stream.</summary>
    public bool Load(byte[] data)
    {
        Close();
        if (data.Length < 12 || BinaryPrimitives.ReadUInt32BigEndian(data) != RlfDecoder.Tag("RIFF")
            || BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8)) != RlfDecoder.Tag("AVI "))
        {
            return false;
        }

        var header = new Header();
        int fileSize = Math.Min(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)), data.Length);
        ParseChunks(data, 12, fileSize, header);
        if (header.Rate == 0 || header.Scale == 0)
        {
            return false;
        }

        AddTrack(new AviVideoTrack(header));
        return true;
    }

    private static void ParseChunks(byte[] data, int pos, int end, Header header)
    {
        while (pos + 8 <= end)
        {
            uint tag = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos));
            int size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos + 4));
            int body = pos + 8;
            if (size < 0 || body + size > data.Length)
            {
                return;
            }

            if (tag == RlfDecoder.Tag("LIST") && size >= 4)
            {
                // the movie list is passed over; the header and stream lists are read into
                if (BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(body)) != RlfDecoder.Tag("movi"))
                {
                    ParseChunks(data, body + 4, body + size, header);
                }
            }
            else if (tag == RlfDecoder.Tag("avih") && size >= 20)
            {
                header.TotalFrames = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(body + 16));
            }
            else if (tag == RlfDecoder.Tag("strh") && size >= 36)
            {
                header.InVideoStream = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(body)) == RlfDecoder.Tag("vids") && header.Rate == 0;
                if (header.InVideoStream)
                {
                    header.Scale = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(body + 20));
                    header.Rate = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(body + 24));
                }
            }
            else if (tag == RlfDecoder.Tag("strf") && header.InVideoStream && size >= 12)
            {
                header.Width = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(body + 4));
                header.Height = Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(body + 8)));
                header.InVideoStream = false;
            }

            pos = body + size + (size & 1);
        }
    }

    private sealed class Header
    {
        public int TotalFrames { get; set; }

        public uint Scale { get; set; }

        public uint Rate { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }

        public bool InVideoStream { get; set; }
    }

    private sealed class AviVideoTrack(Header header) : FixedRateVideoTrack
    {
        private int _curFrame = -1;

        public override int Width => header.Width;

        public override int Height => header.Height;

        public override int CurFrame => _curFrame;

        public override int FrameCount => header.TotalFrames;

        protected override (long Numerator, long Denominator) FrameRate => (header.Rate, header.Scale);

        public override Surface555? DecodeNextFrame()
        {
            _curFrame++;
            return null;
        }

        public override bool Seek(int frame)
        {
            _curFrame = frame - 1;
            return true;
        }
    }
}
