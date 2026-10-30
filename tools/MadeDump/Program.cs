using Gue.Audio;
using Gue.Core.Graphics;
using Gue.Core.Hosting;
using Gue.Made;
using Gue.Made.Detection;
using Gue.Made.Resources;

// madedump <game folder> <output folder>
//
// Pictures with a palette of their own are written in it. Sprites and animation frames carry no
// palette, so they borrow the last background's: their colours are only a guide.
if (args.Length != 2)
{
    Console.Error.WriteLine("usage: madedump <game folder> <output folder>");
    return 2;
}

var registry = new EngineRegistry().Add(new MadeEngineProvider());
if (registry.DetectInDirectory(args[0]) is not var (container, games))
{
    Console.Error.WriteLine($"No MADE game found in {args[0]}.");
    return 1;
}

var detected = (MadeDetectedGame)games[0];
var (_, resourceFile) = MadeEngine.DataFiles(detected.Description.Features);
using var reader = new ResourceReader(container.Open(resourceFile));
string output = args[1];
Console.WriteLine($"{detected} from {container.Path}");

foreach (var type in reader.Types.OrderBy(t => t))
{
    Console.WriteLine($"  {ResourceType.Name(type)}: {reader.Count(type)} slots");
}

var palette = Grayscale();
int failures = 0;

Dump("pictures", ResourceType.Flex, (index, dir) =>
{
    var picture = reader.GetPicture(index)!;
    if (picture.HasPalette)
    {
        palette = Full(picture.Palette);
    }

    Png(Path.Combine(dir, $"{index:D4}{(picture.HasPalette ? "-bg" : string.Empty)}.png"), picture.Picture, palette);
});

Dump("animations", ResourceType.Anim, (index, dir) =>
{
    var animation = reader.GetAnimation(index)!;
    for (int frame = 0; frame < animation.Count; frame++)
    {
        Png(Path.Combine(dir, $"{index:D4}-{frame:D2}.png"), animation.GetFrame(frame), palette);
    }
});

Dump("fonts", ResourceType.Font, (index, dir) =>
{
    var font = reader.GetFont(index)!;
    var sheet = new Surface8(16 * 9, 15 * (font.Height + 1));
    for (int c = 28; c < 256; c++)
    {
        int x0 = (c - 28) % 16 * 9, y0 = (c - 28) / 16 * (font.Height + 1);
        var rows = font.GetChar(c);
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                if ((rows[y] & (0x80 >> x)) != 0)
                {
                    sheet[x0 + x, y0 + y] = 255;
                }
            }
        }
    }

    Png(Path.Combine(dir, $"{index:D4}.png"), sheet, Grayscale());
});

Dump("menus", ResourceType.Menu, (index, dir) =>
{
    var menu = reader.GetMenu(index)!;
    var lines = Enumerable.Range(0, menu.Count).Select(i => $"{i:D2}: {menu.GetString(i)}");
    File.WriteAllLines(Path.Combine(dir, $"{index:D4}.txt"), lines);
});

// the rate Return to Zork sets with sfSetSoundRate
Dump("sounds", ResourceType.Snds, (index, dir) =>
{
    var sound = reader.GetSound(index)!;
    var samples = new short[sound.Samples.Length];
    for (int i = 0; i < samples.Length; i++)
    {
        samples[i] = (short)((sound.Samples[i] - 128) << 8);
    }

    File.WriteAllBytes(Path.Combine(dir, $"{index:D4}.wav"), WavWriter.Encode(samples, 11127, 1));
});

Console.WriteLine(failures == 0 ? "All resources decoded." : $"{failures} resources failed.");
return failures == 0 ? 0 : 1;

void Dump(string folder, uint type, Action<int, string> write)
{
    var dir = Directory.CreateDirectory(Path.Combine(output, folder)).FullName;
    int written = 0;
    for (int index = 1; index < reader.Count(type); index++)
    {
        if (reader.GetRaw(type, index) is null)
        {
            continue;
        }

        try
        {
            write(index, dir);
            written++;
        }
        catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException)
        {
            Console.Error.WriteLine($"  {folder} {index}: {e.GetType().Name}: {e.Message}");
            failures++;
        }
    }

    Console.WriteLine($"  wrote {written} {folder}");
}

static void Png(string path, Surface8 surface, Rgb[] colors) => File.WriteAllBytes(path, PngWriter.Encode(surface, colors));

static Rgb[] Full(Rgb[] colors)
{
    var full = Grayscale();
    colors.AsSpan(0, Math.Min(colors.Length, 256)).CopyTo(full);
    return full;
}

static Rgb[] Grayscale() => [.. Enumerable.Range(0, 256).Select(i => new Rgb((byte)i, (byte)i, (byte)i))];
