using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZMachine.Detection;

namespace Gue.ZMachine;

/// <summary>Recognises Z-code story files and creates the engine that plays them.</summary>
public sealed class ZMachineEngineProvider : IEngineProvider
{
    /// <summary>The engine id of Infocom's Z-machine games, as <see cref="DetectedGame.EngineId"/> has it.</summary>
    public const string EngineId = "zmachine";

    /// <inheritdoc/>
    public string Id => EngineId;

    /// <summary>Where detection and the engines write their messages.</summary>
    public ILog Log { get; init; } = NullLog.Instance;

    /// <inheritdoc/>
    public IReadOnlyList<DetectedGame> Detect(IGameContainer game) => new ZMachineDetector(game, Log).Detect();

    /// <inheritdoc/>
    public Engine Create(IHost host, IGameContainer game, DetectedGame detected)
    {
        if (detected is not ZMachineDetectedGame story)
        {
            throw new ArgumentException("Not a Z-machine detection result.", nameof(detected));
        }

        return new ZMachineEngine(host, game, story);
    }
}
