namespace Gue.Host.Browser;

/// <summary>
/// Sealed: a page places the player and sets its parameters, rather than deriving from it, and the
/// render tree the Razor compiler generates stays out of the package's public API.
/// </summary>
public sealed partial class GuePlayer;
