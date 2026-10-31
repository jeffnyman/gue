using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZMachine.Detection;

namespace Gue.ZMachine;

/// <summary>Recognises Z-code story files and creates the engine that plays them.</summary>
public sealed class ZMachineEngineProvider : IEngineProvider
{
    public const string EngineId = "zmachine";

    public string Id => EngineId;

    public ILog Log { get; init; } = NullLog.Instance;

    public IReadOnlyList<DetectedGame> Detect(IGameContainer game) => new ZMachineDetector(game, Log).Detect();

    public Engine Create(IHost host, IGameContainer game, DetectedGame detected)
    {
        if (detected is not ZMachineDetectedGame story)
        {
            throw new ArgumentException("Not a Z-machine detection result.", nameof(detected));
        }

        return new ZMachineEngine(host, game, story);
    }
}
