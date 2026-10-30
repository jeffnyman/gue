using System.Buffers.Binary;
using Gue.Core.Graphics;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZVision;
using Gue.ZVision.Detection;
using Gue.ZVision.Files;

// ZVisionDump <game folder or .iso> [--game ID] [--list] [--extract DIR] [--tgz DIR] [--match PATTERN]
//   --list       every file the game can open, with where it is found
//   --extract    copy the files (those matching --match) to DIR
//   --tgz        write the TGZ images (those matching --match) to DIR as PNG
if (args.Length == 0)
{
    Console.Error.WriteLine("usage: ZVisionDump <game folder or .iso> [--game ID] [--list] [--extract DIR] [--tgz DIR] [--match PATTERN]");
    return 2;
}

string? gameId = null, extract = null, tgz = null, pattern = "*";
bool list = false;
for (int i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--game" when i + 1 < args.Length: gameId = args[++i]; break;
        case "--extract" when i + 1 < args.Length: extract = args[++i]; break;
        case "--tgz" when i + 1 < args.Length: tgz = args[++i]; break;
        case "--match" when i + 1 < args.Length: pattern = args[++i]; break;
        case "--list": list = true; break;
        default:
            Console.Error.WriteLine($"Unknown or incomplete argument: {args[i]}");
            return 2;
    }
}

var log = new TextWriterLog(Console.Error, LogLevel.Info);
var registry = new EngineRegistry().Add(new ZVisionEngineProvider { Log = log });
var found = registry.DetectAt(args[0]);
foreach (var (container, games) in found)
{
    foreach (var game in games)
    {
        Console.WriteLine($"{game}  in {container.Name}");
    }
}

var chosen = found.SelectMany(f => f.Games.Select(g => (f.Container, Game: (ZVisionDetectedGame)g)))
    .FirstOrDefault(f => gameId is null || f.Game.GameId.Equals(gameId, StringComparison.OrdinalIgnoreCase));
if (chosen.Game is null)
{
    Console.Error.WriteLine($"No Z-Vision game{(gameId is null ? string.Empty : $" '{gameId}'")} found in {args[0]}.");
    return 1;
}

var files = GameFiles.Open(chosen.Container, chosen.Game.Description.Game, log);
var all = files.EnumerateFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
Console.WriteLine($"{chosen.Game.Title}: {files.ZixFile}, {files.Folders.Count()} folders, {files.Archives.Count()} archives, {all.Count} files; {files.MissingDirectories.Count} folders and {files.MissingFiles.Count} files the index lists are missing.");
foreach (var archive in files.Archives)
{
    Console.WriteLine($"  {archive.Name}: {archive.Entries.Count} files{(archive.IsXored ? ", XORed" : string.Empty)}");
}

foreach (var missing in files.MissingDirectories.Concat(files.MissingFiles).Take(20))
{
    Console.WriteLine($"  missing: {missing}");
}

var selected = all.Where(f => GameFiles.MatchString(f.Name, pattern)).ToList();
if (list)
{
    foreach (var (name, where) in selected)
    {
        Console.WriteLine($"{name,-16} {files.Length(name),10}  {where}");
    }
}

if (extract is not null)
{
    Directory.CreateDirectory(extract);
    foreach (var (name, _) in selected)
    {
        File.WriteAllBytes(Path.Combine(extract, name), files.ReadAllBytes(name));
    }

    Console.WriteLine($"Extracted {selected.Count} files to {extract}.");
}

if (tgz is not null)
{
    Directory.CreateDirectory(tgz);
    int written = 0, skipped = 0;
    foreach (var (name, _) in selected.Where(f => f.Name.EndsWith(".tga", StringComparison.OrdinalIgnoreCase)))
    {
        if (Tgz(files.ReadAllBytes(name)) is { } image)
        {
            File.WriteAllBytes(Path.Combine(tgz, Path.ChangeExtension(name, ".png")), PngWriter.Encode(image));
            written++;
        }
        else
        {
            skipped++;
        }
    }

    Console.WriteLine($"Wrote {written} TGZ images to {tgz}; {skipped} .tga files were true TGA, left for the renderer.");
}

return 0;

// RenderManager::readImageToSurface's TGZ branch: "TGZ\0", the decompressed size, width and
// height, then RGB 555 pixels packed with LZSS. Panoramas are stored transposed and come out on
// their side here.
static Surface32? Tgz(byte[] data)
{
    if (data.Length < 16 || BinaryPrimitives.ReadUInt32BigEndian(data) != 0x54475A00)
    {
        return null;
    }

    int pixels = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) / 2;
    int width = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8));
    int height = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12));
    var raw = LzssReadStream.Decompress(new MemoryStream(data, 16, data.Length - 16), pixels * 2);
    var image = new Surface32(width, height);
    for (int i = 0; i < Math.Min(pixels, width * height); i++)
    {
        int c = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(i * 2));
        int r = (c >> 10) & 0x1F, g = (c >> 5) & 0x1F, b = c & 0x1F;
        image.Pixels[i] = (uint)((((r << 3) | (r >> 2)) << 16) | (((g << 3) | (g >> 2)) << 8) | (b << 3) | (b >> 2));
    }

    return image;
}
