namespace Gue.Made.Resources;

/// <summary>The four-character resource type tags of a MADE resource archive, read big-endian.</summary>
internal static class ResourceType
{
    public const uint Arch = 'A' << 24 | 'R' << 16 | 'C' << 8 | 'H';
    public const uint Free = 'F' << 24 | 'R' << 16 | 'E' << 8 | 'E';
    public const uint Omni = 'O' << 24 | 'M' << 16 | 'N' << 8 | 'I';
    public const uint Flex = 'F' << 24 | 'L' << 16 | 'E' << 8 | 'X';
    public const uint Snds = 'S' << 24 | 'N' << 16 | 'D' << 8 | 'S';
    public const uint Anim = 'A' << 24 | 'N' << 16 | 'I' << 8 | 'M';
    public const uint Menu = 'M' << 24 | 'E' << 16 | 'N' << 8 | 'U';
    public const uint Font = 'F' << 24 | 'O' << 16 | 'N' << 8 | 'T';
    public const uint Xmid = 'X' << 24 | 'M' << 16 | 'I' << 8 | 'D';
    public const uint Midi = 'M' << 24 | 'I' << 16 | 'D' << 8 | 'I';

    public static string Name(uint tag) => string.Create(4, tag, static (span, t) =>
    {
        for (int i = 0; i < 4; i++)
        {
            span[i] = (char)((t >> (24 - i * 8)) & 0xFF);
        }
    });
}
