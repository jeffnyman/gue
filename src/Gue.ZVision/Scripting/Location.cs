namespace Gue.ZVision.Scripting;

/// <summary>
/// Where the player is: world, room, node and view letters (the script files are named after
/// them: "t.scr", "ta.scr", "ta20.scr"), and the panorama offset. ScummVM's <c>Location</c>;
/// two locations are the same place whatever their offsets.
/// </summary>
internal readonly record struct Location(char World, char Room, char Node, char View, uint Offset = 0)
{
    /// <summary>The start of both games: "gary".</summary>
    public static Location Start => new('g', 'a', 'r', 'y');

    /// <summary>Location(): no place yet, "\0\0\0\0".</summary>
    public static Location None => default;

    public bool SamePlace(Location other) => World == other.World && Room == other.Room && Node == other.Node && View == other.View;

    /// <summary>Whether this is the place the four letters name ("0000" asks for the previous location).</summary>
    public bool Is(string name) => name.Length == 4 && World == name[0] && Room == name[1] && Node == name[2] && View == name[3];

    public override string ToString() => World == 0 ? "(none)" : $"{World}{Room}{Node}{View}";
}
