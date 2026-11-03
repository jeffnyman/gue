using System.Buffers.Binary;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Video;

/// <summary>
/// The games' own run-length animations, port of ScummVM's <c>RLFDecoder</c>
/// (<c>zvision/video/rlf_decoder.cpp</c>): RGB 555 frames, each either whole (ELRH) or the
/// changes from the one before (ELHD), at a fixed frame time.
/// </summary>
internal sealed class RlfDecoder(Func<uint> millis) : VideoDecoder(millis)
{
    /// <summary>loadStream: false (with nothing loaded) when the data does not start with "FELR".</summary>
    public bool Load(byte[] data)
    {
        Close();
        if (data.Length < 4 || BinaryPrimitives.ReadUInt32BigEndian(data) != Tag("FELR"))
        {
            return false;
        }

        AddTrack(new RlfVideoTrack(data));
        return true;
    }

    internal static uint Tag(string tag) => (uint)(tag[0] << 24 | tag[1] << 16 | tag[2] << 8 | tag[3]);

    private sealed class RlfVideoTrack : FixedRateVideoTrack
    {
        private readonly Frame[] _frames;
        private readonly List<int> _completeFrames = [];
        private readonly Surface555 _currentFrameBuffer;
        private readonly int _width;
        private readonly int _height;
        private readonly uint _frameTime;
        private int _displayedFrame = -1;

        public RlfVideoTrack(byte[] data)
        {
            // the header, the frame count, and past the parts not needed to the size and the frame time
            int pos = 4;
            pos += 12;
            int frameCount = (int)ReadUInt32(data, ref pos);
            pos += 136;
            _width = (int)ReadUInt32(data, ref pos);
            _height = (int)ReadUInt32(data, ref pos);
            pos += 12;
            _frameTime = ReadUInt32(data, ref pos) / 10;

            _currentFrameBuffer = new Surface555(_width, _height);
            _frames = new Frame[frameCount];
            for (int i = 0; i < frameCount; i++)
            {
                _frames[i] = ReadNextFrame(data, ref pos, i);
            }
        }

        public override int Width => _width;

        public override int Height => _height;

        public override int CurFrame => _displayedFrame;

        public override int FrameCount => _frames.Length;

        protected override (long Numerator, long Denominator) FrameRate => (1000, _frameTime);

        public override bool Seek(int frame)
        {
            if (_displayedFrame == frame)
            {
                return true;
            }

            // from the nearest whole frame at or before the one wanted, or from where it is when that is nearer
            int closestFrame = _displayedFrame;
            int distance = frame - closestFrame;
            if (distance < 0)
            {
                foreach (int complete in _completeFrames)
                {
                    if (complete > frame)
                    {
                        break;
                    }

                    closestFrame = complete;
                }
            }
            else
            {
                foreach (int complete in _completeFrames)
                {
                    int newDistance = frame - complete;
                    if (newDistance < 0)
                    {
                        break;
                    }

                    if (newDistance < distance)
                    {
                        closestFrame = complete;
                        distance = newDistance;
                    }
                }
            }

            for (int i = closestFrame; i < frame; i++)
            {
                ApplyFrameToCurrent(i);
            }

            _displayedFrame = frame - 1;
            return true;
        }

        public override Surface555? DecodeNextFrame()
        {
            if (_displayedFrame >= _frames.Length)
            {
                return null;
            }

            _displayedFrame++;
            ApplyFrameToCurrent(_displayedFrame);
            return _currentFrameBuffer;
        }

        private static uint ReadUInt32(byte[] data, ref int pos)
        {
            uint value = pos + 4 <= data.Length ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos)) : 0;
            pos += 4;
            return value;
        }

        private Frame ReadNextFrame(byte[] data, ref int pos, int frameNumber)
        {
            // MARF, the size, two unknowns, the type, the header's size, one more unknown
            pos += 4;
            uint size = ReadUInt32(data, ref pos);
            pos += 8;
            uint type = pos + 4 <= data.Length ? BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos)) : 0;
            pos += 4;
            uint headerSize = ReadUInt32(data, ref pos);
            pos += 4;

            int encodedSize = (int)(size - headerSize);
            int available = Math.Clamp(data.Length - pos, 0, Math.Max(encodedSize, 0));
            var encoded = data.AsSpan(pos, available).ToArray();
            pos += encodedSize;

            var encoding = Encoding.Unknown;
            if (type == Tag("ELHD"))
            {
                encoding = Encoding.Masked;
            }
            else if (type == Tag("ELRH"))
            {
                encoding = Encoding.Simple;
                _completeFrames.Add(frameNumber);
            }

            return new Frame(encoding, encoded);
        }

        private void ApplyFrameToCurrent(int frameNumber)
        {
            var frame = _frames[frameNumber];
            var dest = _currentFrameBuffer.Data;
            if (frame.Encoding == Encoding.Masked)
            {
                DecodeMaskedRunLengthEncoding(frame.Data, dest);
            }
            else if (frame.Encoding == Encoding.Simple)
            {
                DecodeSimpleRunLengthEncoding(frame.Data, dest);
            }
        }

        /// <summary>A negative count copies that many pixels; any other skips count + 1 pixels, leaving what was there.</summary>
        private static void DecodeMaskedRunLengthEncoding(byte[] source, ushort[] dest)
        {
            int sourceOffset = 0;
            int destOffset = 0;
            int sourceSize = source.Length;
            int destSize = dest.Length * 2;
            while (sourceOffset < sourceSize)
            {
                sbyte numberOfSamples = (sbyte)source[sourceOffset];
                sourceOffset++;
                if (numberOfSamples < 0)
                {
                    int numberOfCopy = -numberOfSamples;
                    while (numberOfCopy > 0)
                    {
                        if (sourceOffset + 1 >= sourceSize || destOffset + 1 >= destSize)
                        {
                            return;
                        }

                        dest[destOffset / 2] = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(sourceOffset));
                        sourceOffset += 2;
                        destOffset += 2;
                        numberOfCopy--;
                    }
                }
                else
                {
                    if (sourceOffset + 1 >= sourceSize || destOffset + 1 >= destSize)
                    {
                        return;
                    }

                    destOffset += (numberOfSamples * 2) + 2;
                }
            }
        }

        /// <summary>A negative count copies that many pixels; any other repeats the next pixel count + 2 times.</summary>
        private static void DecodeSimpleRunLengthEncoding(byte[] source, ushort[] dest)
        {
            int sourceOffset = 0;
            int destOffset = 0;
            int sourceSize = source.Length;
            int destSize = dest.Length * 2;
            while (sourceOffset < sourceSize)
            {
                sbyte numberOfSamples = (sbyte)source[sourceOffset];
                sourceOffset++;
                if (numberOfSamples < 0)
                {
                    int numberOfCopy = -numberOfSamples;
                    while (numberOfCopy > 0)
                    {
                        if (sourceOffset + 1 >= sourceSize || destOffset + 1 >= destSize)
                        {
                            return;
                        }

                        dest[destOffset / 2] = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(sourceOffset));
                        sourceOffset += 2;
                        destOffset += 2;
                        numberOfCopy--;
                    }
                }
                else
                {
                    if (sourceOffset + 1 >= sourceSize)
                    {
                        return;
                    }

                    ushort sampleColor = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(sourceOffset));
                    sourceOffset += 2;
                    int numberOfCopy = numberOfSamples + 2;
                    while (numberOfCopy > 0)
                    {
                        if (destOffset + 1 >= destSize)
                        {
                            return;
                        }

                        dest[destOffset / 2] = sampleColor;
                        destOffset += 2;
                        numberOfCopy--;
                    }
                }
            }
        }

        private enum Encoding
        {
            Unknown,
            Masked,
            Simple,
        }

        private readonly record struct Frame(Encoding Encoding, byte[] Data);
    }
}
