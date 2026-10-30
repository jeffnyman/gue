namespace Gue.Made.Detection;

/// <summary>
/// The Return to Zork rows of ScummVM's <c>engines/made/detection_tables.h</c>. Entries on
/// rtzcd.dat find an installed game; entries on rtzcd.red find the packed file as it ships.
/// </summary>
internal static class MadeDetectionTables
{
    private const string En = "en";

    public static readonly IReadOnlyList<MadeGameDescription> Games =
    [
        Rtz("V1.0, 9/15/93, installed, CD", En, MadeFeatures.Cd,
            new MadeFileEntry("rtzcd.dat", "e95c38ded389e39cfbf87a8cb250b12e")),
        Rtz("V1.0, 9/15/93, CD", En, MadeFeatures.CdCompressed,
            new MadeFileEntry("rtzcd.red", "cd8b62ece4677c438688c1de3f5379b9")),
        Rtz("V1.1, 12/7/93, installed, CD", En, MadeFeatures.Cd,
            new MadeFileEntry("rtzcd.dat", "a1db8c97a78dae10f91d356f16ad07b8", 536064)),
        Rtz("V1.1, 12/7/93, CD", En, MadeFeatures.CdCompressed,
            new MadeFileEntry("rtzcd.red", "c4e2430e6b6c6ff1562a80fb4a9df24c", 276177)),
        Rtz("V1.1, 12/7/93, CD", En, MadeFeatures.CdCompressed,
            new MadeFileEntry("rtzcd.red", "c4e2430e6b6c6ff1562a80fb4a9df24c", 276466)),
        Rtz("V1.2, 9/29/94, installed, CD", En, MadeFeatures.Cd,
            new MadeFileEntry("rtzcd.dat", "9d740378da2d16e83d0d0efff01bf83a")),
        Rtz("V1.2, 9/29/94, CD", En, MadeFeatures.CdCompressed,
            new MadeFileEntry("rtzcd.red", "946997d8b0aa6cb4e848bad02a1fc3d2", 276584),
            new MadeFileEntry("rtzcd.prj", "974d74410c3c29d50e857863e8bf40e2", 43016792)),
        Rtz("V1.2, 9/29/94, installed, CD", "de", MadeFeatures.Cd,
            new MadeFileEntry("rtzcd.dat", "9d740378da2d16e83d0d0efff01bf83a", 525824)),
        Rtz("V1.2, 4/18/95, CD", "de", MadeFeatures.CdCompressed,
            new MadeFileEntry("rtzcd.red", "946997d8b0aa6cb4e848bad02a1fc3d2", 355442)),
        Rtz("V1.2, 3/31/95, installed, CD", "it", MadeFeatures.Cd,
            new MadeFileEntry("rtzcd.dat", "5b86035aed0277f96e3d173542b5364a", 523776)),
        Rtz("V1.2, 3/31/95, CD", "it", MadeFeatures.CdCompressed,
            new MadeFileEntry("rtzcd.red", "946997d8b0aa6cb4e848bad02a1fc3d2", 354971)),
        Rtz("V1.2, 5/13/95, installed, CD", "fr", MadeFeatures.Cd,
            new MadeFileEntry("rtzcd.dat", "bde8251a8e34e87c54e3f93147d56c9e", 523776)),
        Rtz("V1.2, 3/31/95, CD", "fr", MadeFeatures.CdCompressed,
            new MadeFileEntry("rtzcd.red", "946997d8b0aa6cb4e848bad02a1fc3d2", 354614)),
        Rtz("V1.2, 9/29/94, CD", "ko", MadeFeatures.CdCompressed,
            new MadeFileEntry("rtzcd.red", "946997d8b0aa6cb4e848bad02a1fc3d2", 276584),
            new MadeFileEntry("rtzcd.prj", "3c8644f7ce77b74968637c035c3532d8", 48083511)),
        Rtz("Floppy", En, MadeFeatures.Floppy,
            new MadeFileEntry("rtz.prj", "764d02f52ce1c219f2c0066677fba4ce")),
        Rtz("Demo", En, MadeFeatures.Demo,
            new MadeFileEntry("demo.dat", "2a6a1354bd5346fad4aee08e5b56caaa", 34304),
            new MadeFileEntry("demo.prj", "46891bd6e5180228fe4b3253d500997b", 1675348)),
    ];

    private static MadeGameDescription Rtz(string extra, string language, MadeFeatures features, params MadeFileEntry[] files)
        => new("rtz", extra, files, language, MadeGameId.Rtz, features, Version: 3);
}
