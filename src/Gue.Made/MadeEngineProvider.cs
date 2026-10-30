using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.Made.Detection;

namespace Gue.Made;

/// <summary>Recognises Return to Zork and creates its engine. Port of ScummVM's MADE metaengine.</summary>
public sealed class MadeEngineProvider : IEngineProvider
{
    public const string EngineId = "made";

    public string Id => EngineId;

    public ILog Log { get; init; } = NullLog.Instance;

    public IReadOnlyList<DetectedGame> Detect(IGameContainer game) => new MadeDetector(game, Log).Detect();

    public Engine Create(IHost host, IGameContainer game, DetectedGame detected)
    {
        if (detected is not MadeDetectedGame made)
        {
            throw new ArgumentException("Not a MADE detection result.", nameof(detected));
        }

        return new MadeEngine(host, game, made);
    }
}
