namespace Gue.ZVision.Detection;

/// <summary>
/// ScummVM's <c>engines/zvision/detection_tables.h</c>. Left out: the Zork Nemesis Mac row,
/// which ScummVM marks unsupported and which hashes the files' Mac data forks.
/// </summary>
internal static class ZVisionDetectionTables
{
    public const string NemesisTitle = "Zork Nemesis: The Forbidden Lands";
    public const string GrandInquisitorTitle = "Zork: Grand Inquisitor";

    public static readonly IReadOnlyList<ZVisionGameDescription> Games =
    [
        Nemesis(string.Empty, "en", "dos", ZVisionFeatures.None,
            File("CSCR.ZFS", "88226e51a205d2e50c67a5237f3bd5f2", 2397741),
            File("ASCR.ZFS", "9a1e1a48a56cf12a22bad2d2e47f6c92", 917452)),
        Nemesis(string.Empty, "fr", "dos", ZVisionFeatures.None,
            File("CSCR.ZFS", "f04113357b4748c13efcb58b4629887c", 2577873),
            File("NEMESIS.STR", "333bcb17bbb7f57cae742fbbe44f56f3", 9219)),
        Nemesis(string.Empty, "de", "dos", ZVisionFeatures.None,
            File("CSCR.ZFS", "f04113357b4748c13efcb58b4629887c", 2577873),
            File("NEMESIS.STR", "3d1a12b907751653866cffc6d4dfb331", 9505)),
        Nemesis(string.Empty, "it", "dos", ZVisionFeatures.None,
            File("CSCR.ZFS", "f04113357b4748c13efcb58b4629887c", 2577873),
            File("NEMESIS.STR", "7c568feca8d9f9ae855c47183612c305", 9061)),
        Nemesis(string.Empty, "ko", "dos", ZVisionFeatures.None,
            File("CSCR.ZFS", "88226e51a205d2e50c67a5237f3bd5f2", 2397741),
            File("ASCR.ZFS", "127f59f96be3d13eafac665eeede080d", 765413)),
        Nemesis("Demo", "en", "windows", ZVisionFeatures.Demo,
            File("SCRIPTS.ZFS", "64f1e881394e9462305104f99513c833", 380539)),
        GrandInquisitor("CD", "en", "windows", ZVisionFeatures.None,
            File("SCRIPTS.ZFS", "81efd40ecc3d22531e211368b779f17f", 8336944)),
        GrandInquisitor("CD", "fr", "windows", ZVisionFeatures.None,
            File("SCRIPTS.ZFS", "4d1ec4ade7ecc9ee9ec591d43ca3d213", 8338133)),
        GrandInquisitor("CD", "de", "windows", ZVisionFeatures.None,
            File("SCRIPTS.ZFS", "b7ac7e331b9b7f884590b0b325b560c8", 8338133)),
        GrandInquisitor("CD", "es", "windows", ZVisionFeatures.None,
            File("SCRIPTS.ZFS", "5cdc4b99c1134053af135aae71326fd1", 8338141)),
        GrandInquisitor("CD", "en", "mac", ZVisionFeatures.None,
            File("SCRIPTS.ZFS", "81efd40ecc3d22531e211368b779f17f", 8336944),
            File("G0LPH10P.RAW", "c0b1f28b1cd1aaeb83c1a3985401bb14", 24462)),
        GrandInquisitor("DVD", "en", "windows", ZVisionFeatures.Dvd,
            File("SCRIPTS.ZFS", "03157a3399513bfaaf8dc6d5ab798b36", 8433326)),
        GrandInquisitor("Demo", "en", "windows", ZVisionFeatures.Demo,
            File("SCRIPTS.ZFS", "71a2494fd2fb999347deb13401e9b998", 304239)),
        GrandInquisitor("CD", "ru", "windows", ZVisionFeatures.None,
            File("SCRIPTS.ZFS", "81efd40ecc3d22531e211368b779f17f", 8336944),
            File("SUBTITLE.ZFS", "4d117c6f4efc8b5d12d7ad47deae5b0b", 717757)),
    ];

    private static ZVisionFileEntry File(string name, string md5, long size) => new(name, md5, size);

    private static ZVisionGameDescription Nemesis(string extra, string language, string platform, ZVisionFeatures features, params ZVisionFileEntry[] files)
        => new("znemesis", extra, files, language, platform, features, ZVisionGameId.Nemesis);

    private static ZVisionGameDescription GrandInquisitor(string extra, string language, string platform, ZVisionFeatures features, params ZVisionFileEntry[] files)
        => new("zgi", extra, files, language, platform, features, ZVisionGameId.GrandInquisitor);
}
