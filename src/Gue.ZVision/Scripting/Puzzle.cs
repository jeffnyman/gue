namespace Gue.ZVision.Scripting;

/// <summary>How a criterion compares a state value: ScummVM's <c>Puzzle::CriteriaOperator</c>.</summary>
internal enum CriteriaOperator
{
    EqualTo,
    NotEqualTo,
    GreaterThan,
    LessThan,
}

/// <summary>Puzzle::StateFlags, kept per state key.</summary>
[Flags]
internal enum PuzzleFlags : uint
{
    None = 0,
    OncePerInst = 0x01,
    Disabled = 0x02,
    DoMeNow = 0x04,
}

/// <summary>
/// One comparison of a puzzle's criteria: a state value against a number or another state value
/// (Puzzle::CriteriaEntry).
/// </summary>
internal sealed record CriteriaEntry(uint Key, CriteriaOperator Operator, uint Argument, bool ArgumentIsAKey);

/// <summary>
/// A puzzle, port of ScummVM's <c>Puzzle</c> (<c>zvision/scripting/puzzle.h</c>): when any of its
/// criteria lists is wholly met (or it has none), its state is set to 1 and its results run.
/// </summary>
internal sealed class Puzzle
{
    public uint Key { get; set; }

    /// <summary>Lists of criteria; the puzzle fires when every entry of any one list holds.</summary>
    public List<List<CriteriaEntry>> CriteriaList { get; } = [];

    public List<ResultAction> ResultActions { get; } = [];

    /// <summary>Whether a state change has already queued the puzzle this cycle.</summary>
    public bool AddedBySetState { get; set; }
}
