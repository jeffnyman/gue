using System.Buffers.Binary;
using Gue.Audio;
using Gue.Core.Hosting;
using Gue.ZVision.Graphics;
using Gue.ZVision.Sound;

namespace Gue.ZVision.Video;

/// <summary>
/// The games' AVI videos, port of ScummVM's <c>Video::AVIDecoder</c> (<c>video/avi_decoder.cpp</c>)
/// with <c>ZorkAVIDecoder</c> (<c>zvision/video/zork_avi_decoder.cpp</c>) for the sound: the
/// header and stream lists, the old index that seeking needs, and the movie list read a chunk at
/// a time as the frames are wanted, the sound kept three frames ahead of the picture. Only what
/// the games' files use is ported: Duck TrueMotion 1 video, and the games' own ADPCM (wave
/// format 17) or plain PCM sound.
/// </summary>
internal sealed class AviDecoder(Func<uint> millis, Mixer mixer, ILog? log = null) : VideoDecoder(millis)
{
    private const int WaveFormatPcm = 1;

    // the games' own ADPCM, whose tag clashes with Microsoft's IMA ADPCM
    private const int WaveFormatZorkPcm = 17;

    // AVIIF_INDEX: a key frame
    private const uint IndexFlagKeyFrame = 0x10;

    private static readonly uint IdRiff = Tag("RIFF");
    private static readonly uint IdAvi = Tag("AVI ");
    private static readonly uint IdList = Tag("LIST");
    private static readonly uint IdRec = Tag("rec ");
    private static readonly uint IdJunk = Tag("JUNK");
    private static readonly uint IdIdx1 = Tag("idx1");

    private readonly List<IndexEntry> _indexEntries = [];
    private readonly List<object> _tracks = [];
    private readonly List<TrackStatus> _videoTracks = [];
    private readonly List<TrackStatus> _audioTracks = [];
    private Stream? _fileStream;
    private bool _decodedHeader;
    private bool _foundMovieList;
    private long _movieListStart;
    private long _movieListEnd;
    private int _totalFrames;

    public static uint Tag(string tag) => RlfDecoder.Tag(tag);

    public override bool IsSeekable => IsVideoLoaded && _indexEntries.Count > 0;

    protected override bool IsRewindable => IsVideoLoaded;

    /// <summary>loadStream: false (with nothing loaded) when the data is not an AVI the games' decoder can play.</summary>
    public bool Load(byte[] data) => Load(new MemoryStream(data, writable: false));

    /// <summary>loadStream: the decoder keeps the stream, which must be seekable, and disposes it on <see cref="Close"/>.</summary>
    public bool Load(Stream stream)
    {
        Close();
        if (stream.Length == 0)
        {
            stream.Dispose();
            return false;
        }

        var header = new byte[12];
        if (stream.Read(header) < 12 || BinaryPrimitives.ReadUInt32BigEndian(header) != IdRiff
            || BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(8)) != IdAvi)
        {
            stream.Dispose();
            return false;
        }

        long fileSize = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        _fileStream = stream;
        while (_fileStream.Position < fileSize && ParseNextChunk())
        {
        }

        if (!_decodedHeader || _tracks.Count == 0 || !_foundMovieList)
        {
            log?.Warning("zvision.video", !_foundMovieList ? "Failed to find 'MOVI' list" : "Failed to parse AVI header");
            Close();
            return false;
        }

        // the track statuses, the first video track the one played
        for (int index = 0; index < _tracks.Count; index++)
        {
            var status = new TrackStatus(_tracks[index], index) { ChunkSearchOffset = _movieListStart };
            if (_tracks[index] is AviAudioTrack audio)
            {
                _audioTracks.Add(status);
                AddTrack(audio);
            }
            else if (_videoTracks.Count == 0)
            {
                _videoTracks.Add(status);
                AddTrack((AviVideoTrack)_tracks[index]);
            }
        }

        CheckTrueMotion1();
        return true;
    }

    public override void Close()
    {
        base.Close();
        _fileStream?.Dispose();
        _fileStream = null;
        _decodedHeader = false;
        _foundMovieList = false;
        _movieListStart = 0;
        _movieListEnd = 0;
        _totalFrames = 0;
        _indexEntries.Clear();
        _tracks.Clear();
        _videoTracks.Clear();
        _audioTracks.Clear();
    }

    private bool ParseNextChunk()
    {
        var head = new byte[8];
        if (_fileStream!.Read(head) < 8)
        {
            return false;
        }

        uint tag = BinaryPrimitives.ReadUInt32BigEndian(head);
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
        if (tag == IdList)
        {
            HandleList(size);
        }
        else if (tag == Tag("avih"))
        {
            var avih = ReadBytes((int)Math.Min(size, 56));
            _totalFrames = avih.Length >= 20 ? BinaryPrimitives.ReadInt32LittleEndian(avih.AsSpan(16)) : 0;
            _fileStream.Position += Math.Max(size, 56) - Math.Min(size, 56);
        }
        else if (tag == Tag("strh"))
        {
            // an unsupported stream ends the parsing, as in ScummVM
            if (!HandleStreamHeader(size))
            {
                return false;
            }
        }
        else if (tag == IdIdx1)
        {
            ReadOldIndex(size);
        }
        else
        {
            // strd, JUNK, metadata and the rest are passed over
            SkipChunk(size);
        }

        return true;
    }

    private void SkipChunk(uint size) => _fileStream!.Position += size + (size & 1);

    private void HandleList(uint listSize)
    {
        uint listType = BinaryPrimitives.ReadUInt32BigEndian(ReadBytes(4));
        listSize -= 4;
        long curPos = _fileStream!.Position;
        if (listType == Tag("movi"))
        {
            _foundMovieList = true;
            _movieListStart = curPos;
            _movieListEnd = _movieListStart + listSize + (listSize & 1);
            _fileStream.Position += listSize;
            return;
        }

        if (listType == Tag("hdrl"))
        {
            _decodedHeader = true;
        }
        else if (listType == Tag("INFO") || listType == Tag("PRMI"))
        {
            _fileStream.Position += listSize;
            return;
        }

        while (_fileStream.Position - curPos < listSize && ParseNextChunk())
        {
        }
    }

    private bool HandleStreamHeader(uint size)
    {
        var strh = ReadBytes((int)size);
        if (strh.Length < 48)
        {
            return false;
        }

        uint streamType = BinaryPrimitives.ReadUInt32BigEndian(strh);
        var streamHeader = new StreamHeader(
            streamType,
            BinaryPrimitives.ReadUInt32BigEndian(strh.AsSpan(4)),
            BinaryPrimitives.ReadUInt32LittleEndian(strh.AsSpan(20)),
            BinaryPrimitives.ReadUInt32LittleEndian(strh.AsSpan(24)),
            BinaryPrimitives.ReadUInt32LittleEndian(strh.AsSpan(44)));
        if (streamType == Tag("mids"))
        {
            log?.Warning("zvision.video", "Unhandled MIDI/Text stream");
            return false;
        }

        if (BinaryPrimitives.ReadUInt32BigEndian(ReadBytes(4)) != Tag("strf"))
        {
            log?.Warning("zvision.video", "Could not find STRF tag");
            return false;
        }

        uint strfSize = BinaryPrimitives.ReadUInt32LittleEndian(ReadBytes(4));
        long startPos = _fileStream!.Position;
        var strf = ReadBytes((int)strfSize);
        if (streamType == Tag("vids"))
        {
            if (strf.Length < 20)
            {
                return false;
            }

            // BITMAPINFOHEADER: the size and the compression's four letters
            uint compression = BinaryPrimitives.ReadUInt32BigEndian(strf.AsSpan(16));
            if (compression != Tag("DUCK") && compression != Tag("duck"))
            {
                // ScummVM has codecs for other videos, but the games' are all TrueMotion 1
                log?.Warning("zvision.video", $"Unsupported AVI video compression {TagName(compression)}");
                return false;
            }

            _tracks.Add(new AviVideoTrack(
                _totalFrames,
                streamHeader,
                BinaryPrimitives.ReadInt32LittleEndian(strf.AsSpan(4)),
                BinaryPrimitives.ReadInt32LittleEndian(strf.AsSpan(8))));
        }
        else if (streamType == Tag("auds"))
        {
            if (strf.Length < 16)
            {
                return false;
            }

            int formatTag = BinaryPrimitives.ReadUInt16LittleEndian(strf);
            int channels = BinaryPrimitives.ReadUInt16LittleEndian(strf.AsSpan(2));
            int samplesPerSec = BinaryPrimitives.ReadInt32LittleEndian(strf.AsSpan(4));

            // AVI counts both channels in the sample size
            uint sampleSize = channels == 2 ? streamHeader.SampleSize / 2 : streamHeader.SampleSize;
            if (formatTag != WaveFormatZorkPcm && formatTag != WaveFormatPcm)
            {
                log?.Warning("zvision.video", $"Unsupported AVI audio format {formatTag}");
            }

            _tracks.Add(new AviAudioTrack(mixer, formatTag, channels, samplesPerSec, sampleSize));
        }

        _fileStream.Position = startPos + strfSize;
        return true;
    }

    private void ReadOldIndex(uint size)
    {
        uint entryCount = size / 16;
        var data = ReadBytes((int)(entryCount * 16));
        _fileStream!.Position += size - entryCount * 16 + (size & 1);
        if (entryCount == 0)
        {
            return;
        }

        // the offsets are from the start of the file, or from the movie list's type
        bool isAbsolute = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) == _movieListStart;
        for (int i = 0; i < entryCount; i++)
        {
            var entry = data.AsSpan(i * 16);
            long offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            if (!isAbsolute)
            {
                offset += _movieListStart - 4;
            }

            _indexEntries.Add(new IndexEntry(
                BinaryPrimitives.ReadUInt32BigEndian(entry),
                BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]),
                offset,
                BinaryPrimitives.ReadUInt32LittleEndian(entry[12..])));
        }
    }

    /// <summary>checkTruemotion1: the picture's size is the first frame's, whatever the header says.</summary>
    private void CheckTrueMotion1()
    {
        if (_videoTracks.Count == 0)
        {
            return;
        }

        var status = _videoTracks[0];
        var track = (AviVideoTrack)status.Track;
        HandleNextPacket(status);
        if (track.DecodeNextFrame() is { } frame)
        {
            track.ForceDimensions(frame.Width, frame.Height);
        }

        Rewind();
    }

    protected override void ReadNextPacket()
    {
        foreach (var status in _videoTracks)
        {
            HandleNextPacket(status);
        }

        foreach (var status in _audioTracks)
        {
            HandleNextPacket(status);
        }
    }

    private void HandleNextPacket(TrackStatus status)
    {
        if (status.ChunkSearchOffset + 8 >= _movieListEnd)
        {
            EndOfPackets(status);
            return;
        }

        if (status.Track is AviAudioTrack && !ShouldQueueAudio(status))
        {
            return;
        }

        _fileStream!.Position = status.ChunkSearchOffset;
        var head = new byte[8];
        for (;;)
        {
            if (_fileStream.Position + 8 >= _movieListEnd || _fileStream.Read(head) < 8)
            {
                EndOfPackets(status);
                break;
            }

            uint nextTag = BinaryPrimitives.ReadUInt32BigEndian(head);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
            if (nextTag == IdList)
            {
                // a list of chunks: ScummVM stops with an error when it is not 'rec '
                _fileStream.Position += 4;
                continue;
            }

            if (nextTag == IdJunk || nextTag == IdIdx1 || GetStreamIndex(nextTag) != status.Index)
            {
                SkipChunk(size);
                continue;
            }

            byte[]? chunk = null;
            if (size != 0)
            {
                chunk = ReadBytes((int)size);
                _fileStream.Position += size & 1;
            }

            if (status.Track is AviAudioTrack audio)
            {
                audio.QueueSound(chunk ?? []);
                if (!ShouldQueueAudio(status))
                {
                    break;
                }
            }
            else if (GetStreamType(nextTag) != StreamType("pc"))
            {
                // a palette change would be read here; TrueMotion has no palette
                ((AviVideoTrack)status.Track).DecodeFrame(chunk);
                break;
            }
        }

        status.ChunkSearchOffset = _fileStream.Position;
    }

    private static void EndOfPackets(TrackStatus status)
    {
        // a video that ends early is taken to be at its last frame
        if (status.Track is AviVideoTrack video)
        {
            video.ForceTrackEnd();
        }
    }

    private bool ShouldQueueAudio(TrackStatus status)
    {
        var audio = (AviAudioTrack)status.Track;
        if (_videoTracks.Count == 0)
        {
            return true;
        }

        // three frames ahead is enough for any video, and once the video is over, all of it
        var video = (AviVideoTrack)_videoTracks[0].Track;
        return video.EndOfTrack || audio.CurChunk < video.CurFrame + 3;
    }

    protected override bool RewindTracks()
    {
        if (!base.RewindTracks())
        {
            return false;
        }

        foreach (var status in _videoTracks)
        {
            status.ChunkSearchOffset = _movieListStart;
        }

        foreach (var status in _audioTracks)
        {
            status.ChunkSearchOffset = _movieListStart;
        }

        return true;
    }

    /// <summary>seekIntern: decodes from the key frame before the frame wanted, and queues the sound from that frame's chunk.</summary>
    protected override bool SeekIntern(int frame, uint time)
    {
        var videoTrack = (AviVideoTrack)_videoTracks[0].Track;
        int videoIndex = _videoTracks[0].Index;
        int lastKeyFrame = -1, frameIndex = -1, curFrame = 0;
        for (int i = 0; i < _indexEntries.Count; i++)
        {
            var index = _indexEntries[i];
            if (index.Id == IdRec || GetStreamIndex(index.Id) != videoIndex || GetStreamType(index.Id) == StreamType("pc"))
            {
                continue;
            }

            // the first frame has to be a key frame
            if ((index.Flags & IndexFlagKeyFrame) != 0 || curFrame == 0)
            {
                lastKeyFrame = i;
            }

            if (frame == curFrame)
            {
                frameIndex = i;
                break;
            }

            curFrame++;
        }

        if (frameIndex < 0)
        {
            return false;
        }

        foreach (var status in _audioTracks)
        {
            var audioTrack = (AviAudioTrack)status.Track;
            audioTrack.ResetStream();
            audioTrack.CurChunk = frame;
            int chunksFound = 0;
            for (int j = 0; j < _indexEntries.Count; j++)
            {
                var index = _indexEntries[j];
                if (index.Id == IdRec || GetStreamIndex(index.Id) != status.Index)
                {
                    continue;
                }

                if (chunksFound == frame)
                {
                    _fileStream!.Position = index.Offset + 8;
                    audioTrack.QueueSound(ReadBytes((int)index.Size));
                    status.ChunkSearchOffset = j == _indexEntries.Count - 1 ? _movieListEnd : _indexEntries[j + 1].Offset;
                    break;
                }

                chunksFound++;
            }

            // skipAudio has nothing to skip: a frame's time is where its sound starts
        }

        // decode from the key frame to the frame before the one wanted
        for (int i = lastKeyFrame; i < frameIndex; i++)
        {
            var index = _indexEntries[i];
            if (index.Id == IdRec || GetStreamIndex(index.Id) != videoIndex || GetStreamType(index.Id) == StreamType("pc"))
            {
                continue;
            }

            _fileStream!.Position = index.Offset + 8;
            videoTrack.DecodeFrame(index.Size != 0 ? ReadBytes((int)index.Size) : null);
        }

        videoTrack.SetCurFrame(frame - 1);
        _videoTracks[0].ChunkSearchOffset = _indexEntries[frameIndex].Offset;
        return true;
    }

    private byte[] ReadBytes(int count)
    {
        var bytes = new byte[count];
        int read = _fileStream!.ReadAtLeast(bytes, count, throwOnEndOfStream: false);
        return read == count ? bytes : bytes[..read];
    }

    /// <summary>getStreamIndex: the chunk's first two letters as a hexadecimal number, as strtol reads them.</summary>
    private static int GetStreamIndex(uint tag)
    {
        int value = 0;
        for (int shift = 24; shift >= 16; shift -= 8)
        {
            int digit = HexDigit((char)((tag >> shift) & 0xFF));
            if (digit < 0)
            {
                break;
            }

            value = value * 16 + digit;
        }

        return value;
    }

    private static int HexDigit(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };

    private static ushort GetStreamType(uint tag) => (ushort)tag;

    private static ushort StreamType(string type) => (ushort)(type[0] << 8 | type[1]);

    private static string TagName(uint tag) => new([(char)(tag >> 24), (char)((tag >> 16) & 0xFF), (char)((tag >> 8) & 0xFF), (char)(tag & 0xFF)]);

    private readonly record struct StreamHeader(uint StreamType, uint StreamHandler, uint Scale, uint Rate, uint SampleSize);

    private readonly record struct IndexEntry(uint Id, uint Flags, long Offset, uint Size);

    private sealed class TrackStatus(object track, int index)
    {
        public object Track { get; } = track;

        public int Index { get; } = index;

        public long ChunkSearchOffset { get; set; }
    }

    /// <summary>AVIVideoTrack: TrueMotion 1 frames, each decoded over the last as its chunk is read.</summary>
    private sealed class AviVideoTrack(int frameCount, StreamHeader streamHeader, int width, int height) : FixedRateVideoTrack
    {
        private TrueMotion1Decoder _codec = new();
        private Surface555? _lastFrame;
        private int _curFrame = -1;
        private int _width = width;
        private int _height = Math.Abs(height);

        public override int Width => _width;

        public override int Height => _height;

        public override int CurFrame => _curFrame;

        public override int FrameCount => frameCount;

        protected override (long Numerator, long Denominator) FrameRate => (streamHeader.Rate, streamHeader.Scale);

        public void DecodeFrame(byte[]? chunk)
        {
            // an empty chunk is an empty frame
            _lastFrame = chunk is null ? null : _codec.DecodeFrame(chunk);
            _curFrame++;
        }

        /// <summary>The frame the last chunk gave, which the video decoder's decodeNextFrame returns.</summary>
        public override Surface555? DecodeNextFrame() => _lastFrame;

        public void ForceDimensions(int frameWidth, int frameHeight) => (_width, _height) = (frameWidth, frameHeight);

        public void ForceTrackEnd() => _curFrame = frameCount - 1;

        public void SetCurFrame(int frame) => _curFrame = frame;

        public override bool Seek(int frame) => false;

        public override bool Rewind()
        {
            _curFrame = -1;
            _codec = new TrueMotion1Decoder();
            _lastFrame = null;
            return true;
        }
    }

    /// <summary>
    /// AVIAudioTrack with ZorkAVIAudioTrack: each chunk decoded as it is read and queued. The
    /// games' ADPCM keeps its state from chunk to chunk; plain PCM is 16-bit or unsigned 8-bit.
    /// </summary>
    private sealed class AviAudioTrack : VideoAudioTrack
    {
        private readonly int _formatTag;
        private readonly int _channels;
        private readonly int _samplesPerSec;
        private readonly uint _sampleSize;
        private readonly RawChunkDecoder _decoder;
        private QueuingStream? _queueStream;

        public AviAudioTrack(Mixer mixer, int formatTag, int channels, int samplesPerSec, uint sampleSize)
            : base(mixer)
        {
            _formatTag = formatTag;
            _channels = channels;
            _samplesPerSec = samplesPerSec;
            _sampleSize = sampleSize;
            _decoder = new RawChunkDecoder(channels == 2);
            CreateAudioStream();
        }

        public int CurChunk { get; set; }

        protected override SampleStream? AudioStream => _queueStream;

        protected override bool EndOfData => _queueStream is null || _queueStream.IsEmpty;

        public void QueueSound(byte[] chunk)
        {
            if (_queueStream is not null && chunk.Length > 0)
            {
                _queueStream.Queue(Decode(chunk));
            }

            CurChunk++;
        }

        public void ResetStream()
        {
            CreateAudioStream();
            CurChunk = 0;
            _decoder.Init();
        }

        public override bool Rewind()
        {
            ResetStream();
            return true;
        }

        private void CreateAudioStream()
        {
            int channels = _channels == 2 ? 2 : 1;
            _queueStream = _formatTag is WaveFormatZorkPcm or WaveFormatPcm && _samplesPerSec > 0
                ? new QueuingStream(_samplesPerSec, channels)
                : null;
        }

        private short[] Decode(byte[] chunk)
        {
            int channels = _channels == 2 ? 2 : 1;
            if (_formatTag == WaveFormatZorkPcm)
            {
                // RawChunkStream::readNextChunk: a sample a byte, each chunk starting on the left
                var samples = new short[chunk.Length];
                _decoder.Decode(chunk, samples);
                return samples;
            }

            if (_sampleSize == 2)
            {
                var wide = new short[chunk.Length / 2 / channels * channels];
                for (int i = 0; i < wide.Length; i++)
                {
                    wide[i] = BinaryPrimitives.ReadInt16LittleEndian(chunk.AsSpan(2 * i));
                }

                return wide;
            }

            var bytes = new short[chunk.Length / channels * channels];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (short)((chunk[i] - 128) << 8);
            }

            return bytes;
        }
    }
}
