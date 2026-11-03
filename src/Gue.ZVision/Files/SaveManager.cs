using System.Buffers.Binary;
using System.Text;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZVision.Detection;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting;

namespace Gue.ZVision.Files;

/// <summary>SaveGameHeader: what a save says about itself.</summary>
internal sealed record SaveGameHeader(byte Version, string SaveName, short Year, short Month, short Day, short Hour, short Minutes, uint PlayTime);

/// <summary>
/// Port of ScummVM's <c>SaveManager</c> (<c>file/save_manager.cpp</c>), in ScummVM's own save
/// format so saves go between the two: a ZENG header (version, name, a thumbnail of the screen,
/// the date and the play time) and the state the scripts serialize. The save screen is a
/// location of its own, so what is saved is the state on the way into it. The original games'
/// own saves (<c>nemsav1.sav</c> and so on, among the game's files) can be restored too.
/// </summary>
internal sealed class SaveManager(ZVisionEngine engine)
{
    private const uint SaveGameId = 0x5A454E47; // 'ZENG'
    private const byte SaveOriginal = 0;
    private const byte SaveVersion = 2;
    private const uint ThumbnailTag = 0x54484D42; // 'THMB'
    private const int ThumbnailWidth = 160;
    private const int ThumbnailHeight = 120;

    private byte[]? _tempThumbnail;
    private byte[]? _tempSave;

    private ISaveStore Store => engine.Host.Saves;

    /// <summary>getLastSaveTime: the engine time of the last save.</summary>
    public uint LastSaveTime { get; private set; }

    /// <summary>getSaveStateName: the target and the slot, as ScummVM names them.</summary>
    public string GetSaveStateName(int slot) => $"{engine.Description.GameId}.{slot:D3}";

    /// <summary>
    /// saveGame: the slot written, from the state kept on the way into the save screen when
    /// <paramref name="useSaveBuffer"/> (and nothing when there is none), or from the state now.
    /// </summary>
    public void SaveGame(int slot, string saveName, bool useSaveBuffer)
    {
        if (_tempSave is null && useSaveBuffer)
        {
            return;
        }

        using (var file = Store.OpenWrite(GetSaveStateName(slot)))
        {
            WriteSaveGameHeader(file, saveName, useSaveBuffer);
            if (useSaveBuffer)
            {
                file.Write(_tempSave!);
            }
            else
            {
                engine.ScriptManager.Serialize(file);
            }
        }

        if (useSaveBuffer)
        {
            FlushSaveBuffer();
        }

        LastSaveTime = engine.Millis;
    }

    /// <summary>
    /// loadGame: the slot's state restored and its location entered; a slot below 0 restarts the
    /// game (Grand Inquisitor's death screen). False when the slot has no save or it is not one.
    /// </summary>
    public async ValueTask<bool> LoadGameAsync(int slot)
    {
        var scripts = engine.ScriptManager;
        if (slot < 0)
        {
            RestartGame();
            return true;
        }

        using var saveFile = GetSlotFile(slot);
        if (saveFile is null)
        {
            return false;
        }

        var header = ReadSaveGameHeader(saveFile);
        if (header is null)
        {
            return false;
        }

        await scripts.DeserializeAsync(saveFile);
        if (engine.GameId == ZVisionGameId.Nemesis)
        {
            // Nemesis has no setting for the panorama quality or turning in the game, so a save does not override them
            engine.ApplyDisplaySettings();
            if (scripts.CurrentLocation.Is("tv2f"))
            {
                // WORKAROUND for script bug #6793: tv2f (the stairs) has two states, at the top and the
                // bottom, and a game saved at the bottom restores with every exit disabled; the
                // background is put right and the exit opposite the stairs enabled
                if ((scripts.GetStateFlag(2411) & PuzzleFlags.Disabled) != 0
                    && (scripts.GetStateFlag(2408) & PuzzleFlags.Disabled) != 0
                    && (scripts.GetStateFlag(4652) & PuzzleFlags.Disabled) != 0)
                {
                    engine.RenderManager.SetBackgroundImage("tv2fb21c.tga");
                    scripts.UnsetStateFlag(4652, PuzzleFlags.Disabled);
                }
            }
        }

        engine.TotalPlayTime = TimeSpan.FromSeconds(header.PlayTime);
        return true;
    }

    /// <summary>loadGame(-1): the game started again, its state cleared.</summary>
    public void RestartGame() => engine.ScriptManager.Initialize(restarted: true);

    /// <summary>readSaveGameHeader: the header, with the stream left at the state; null when the file is not a Z-Vision save.</summary>
    public SaveGameHeader? ReadSaveGameHeader(Stream input)
    {
        var reader = new BinaryReader(input, Encoding.Latin1, leaveOpen: true);
        try
        {
            uint tag = BinaryPrimitives.ReverseEndianness(reader.ReadUInt32());

            // an original game's save is the state alone
            if (tag == ScriptManager.SaveTag)
            {
                input.Seek(-4, SeekOrigin.Current);
                return new SaveGameHeader(SaveOriginal, "Original Save", 0, 0, 0, 0, 0, 0);
            }

            if (tag != SaveGameId)
            {
                engine.Log.Warning("zvision.save", "File is not a Z-Vision saved game. Aborting load");
                return null;
            }

            byte version = reader.ReadByte();
            if (version > SaveVersion)
            {
                // ScummVM tells the player and goes on
                engine.Log.Warning("zvision.save", $"This saved game uses version {version}, but this engine only supports up to version {SaveVersion}.");
            }

            var name = new StringBuilder();
            for (byte ch = reader.ReadByte(); ch != 0; ch = reader.ReadByte())
            {
                name.Append((char)ch);
            }

            if (!SkipThumbnail(input))
            {
                return null;
            }

            short year = reader.ReadInt16(), month = reader.ReadInt16(), day = reader.ReadInt16();
            short hour = reader.ReadInt16(), minutes = reader.ReadInt16();
            uint playTime = version >= 2 ? reader.ReadUInt32() : 0;
            return new SaveGameHeader(version, name.ToString(), year, month, day, hour, minutes, playTime);
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    /// <summary>getSlotFile: the slot's save, else the original game's save of that number among the game's files.</summary>
    public Stream? GetSlotFile(int slot)
    {
        var saveFile = Store.OpenRead(GetSaveStateName(slot));
        if (saveFile is null)
        {
            string fileName = engine.GameId == ZVisionGameId.GrandInquisitor ? $"inqsav{slot}.sav" : $"nemsav{slot}.sav";
            if (engine.Files.Exists(fileName) && engine.Files.OpenFile(fileName) is { } original)
            {
                // read into memory, as the header reader seeks
                var memory = new MemoryStream();
                using (original)
                {
                    original.CopyTo(memory);
                }

                memory.Position = 0;
                saveFile = memory;
            }
        }

        return saveFile;
    }

    /// <summary>prepareSaveBuffer: the screen's thumbnail and the state, kept on the way into the save screen.</summary>
    public void PrepareSaveBuffer()
    {
        var thumbnail = new MemoryStream();
        WriteThumbnail(thumbnail);
        _tempThumbnail = thumbnail.ToArray();

        var save = new MemoryStream();
        engine.ScriptManager.Serialize(save);
        _tempSave = save.ToArray();
    }

    public void FlushSaveBuffer()
    {
        _tempThumbnail = null;
        _tempSave = null;
    }

    private void WriteSaveGameHeader(Stream file, string saveName, bool useSaveBuffer)
    {
        var writer = new BinaryWriter(file, Encoding.Latin1, leaveOpen: true);
        writer.Write(BinaryPrimitives.ReverseEndianness(SaveGameId));
        writer.Write(SaveVersion);
        writer.Write(Encoding.Latin1.GetBytes(saveName));
        writer.Write((byte)0);
        if (useSaveBuffer)
        {
            writer.Write(_tempThumbnail!);
        }
        else
        {
            WriteThumbnail(file);
        }

        var now = DateTime.Now;
        writer.Write((short)now.Year);
        writer.Write((short)now.Month);
        writer.Write((short)now.Day);
        writer.Write((short)now.Hour);
        writer.Write((short)now.Minute);
        writer.Write((uint)engine.TotalPlayTime.TotalSeconds);
        writer.Flush();
    }

    /// <summary>
    /// saveThumbnail: the screen at 160 by 120 in RGB 565, in ScummVM's THMB block (version 2,
    /// big-endian). Each pixel is the average of the 4 by 4 it stands for.
    /// </summary>
    private void WriteThumbnail(Stream output)
    {
        var screen = engine.RenderManager.Screen;
        int scaleX = screen.Width / ThumbnailWidth, scaleY = screen.Height / ThumbnailHeight;
        const int HeaderSize = 4 + 4 + 1 + 2 + 2 + 1 + 4 + 4;
        var block = new byte[HeaderSize + ThumbnailWidth * ThumbnailHeight * 2];
        BinaryPrimitives.WriteUInt32BigEndian(block, ThumbnailTag);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(4), (uint)block.Length);
        block[8] = 2;
        BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(9), ThumbnailWidth);
        BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(11), ThumbnailHeight);

        // the pixel format: 2 bytes; red, green, blue and alpha losses 3, 2, 3, 8; shifts 11, 5, 0, 0
        ReadOnlySpan<byte> format = [2, 3, 2, 3, 8, 11, 5, 0, 0];
        format.CopyTo(block.AsSpan(13));
        int pos = HeaderSize;
        for (int ty = 0; ty < ThumbnailHeight; ty++)
        {
            for (int tx = 0; tx < ThumbnailWidth; tx++)
            {
                int r = 0, g = 0, b = 0;
                for (int y = 0; y < scaleY; y++)
                {
                    for (int x = 0; x < scaleX; x++)
                    {
                        var (pr, pg, pb) = Surface555.ToRgb(screen[tx * scaleX + x, ty * scaleY + y]);
                        r += pr;
                        g += pg;
                        b += pb;
                    }
                }

                int n = scaleX * scaleY;
                ushort pixel = (ushort)(((r / n) >> 3) << 11 | ((g / n) >> 2) << 5 | ((b / n) >> 3));
                BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(pos), pixel);
                pos += 2;
            }
        }

        output.Write(block);
    }

    /// <summary>skipThumbnail: past the THMB block; false when there is none.</summary>
    private static bool SkipThumbnail(Stream input)
    {
        long position = input.Position;
        Span<byte> header = stackalloc byte[8];
        if (input.Read(header) < 8)
        {
            input.Position = position;
            return false;
        }

        uint type = BinaryPrimitives.ReadUInt32BigEndian(header);

        // ScummVM takes the 'BMHT' some older saves were written with too
        if (type != ThumbnailTag && type != 0x424D4854)
        {
            input.Position = position;
            return false;
        }

        input.Position = position + BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        return true;
    }
}
