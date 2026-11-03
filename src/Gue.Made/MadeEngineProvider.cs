using Gue.Audio.Mt32;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.Made.Detection;

namespace Gue.Made;

/// <summary>Recognises Return to Zork and creates its engine. Port of ScummVM's MADE metaengine.</summary>
public sealed class MadeEngineProvider : IEngineProvider
{
    /// <summary>The engine id of Return to Zork, as <see cref="DetectedGame.EngineId"/> has it.</summary>
    public const string EngineId = "made";

    /// <inheritdoc/>
    public string Id => EngineId;

    /// <summary>Where detection and the engines write their messages.</summary>
    public ILog Log { get; init; } = NullLog.Instance;

    /// <summary>
    /// The MT-32 or CM-32L ROMs to play the music on, ScummVM's MT-32 device; without them the
    /// music plays on the AdLib.
    /// </summary>
    public Mt32RomSet? Mt32Roms { get; init; }

    /// <inheritdoc/>
    public IReadOnlyList<DetectedGame> Detect(IGameContainer game) => new MadeDetector(game, Log).Detect();

    /// <inheritdoc/>
    public Engine Create(IHost host, IGameContainer game, DetectedGame detected)
    {
        if (detected is not MadeDetectedGame made)
        {
            throw new ArgumentException("Not a MADE detection result.", nameof(detected));
        }

        return new MadeEngine(host, game, made) { Mt32Roms = Mt32Roms };
    }
}
