using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZVision.Detection;

namespace Gue.ZVision;

/// <summary>Recognises Zork Nemesis and Zork: Grand Inquisitor and creates their engine. Port of ScummVM's Z-Vision metaengine.</summary>
public sealed class ZVisionEngineProvider : IEngineProvider
{
    /// <summary>The engine id of Zork Nemesis and Zork: Grand Inquisitor, as <see cref="DetectedGame.EngineId"/> has it.</summary>
    public const string EngineId = "zvision";

    /// <inheritdoc/>
    public string Id => EngineId;

    /// <summary>Where detection and the engines write their messages.</summary>
    public ILog Log { get; init; } = NullLog.Instance;

    /// <inheritdoc/>
    public IReadOnlyList<DetectedGame> Detect(IGameContainer game) => new ZVisionDetector(game, Log).Detect();

    /// <inheritdoc/>
    public Engine Create(IHost host, IGameContainer game, DetectedGame detected)
    {
        if (detected is not ZVisionDetectedGame zvision)
        {
            throw new ArgumentException("Not a Z-Vision detection result.", nameof(detected));
        }

        return new ZVisionEngine(host, game, zvision);
    }
}
