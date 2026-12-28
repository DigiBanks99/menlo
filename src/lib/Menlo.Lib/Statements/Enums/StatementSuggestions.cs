namespace Menlo.Lib.Statements.Enums;

/// <summary>
/// Where the agent is with suggesting lines for a statement's new merchants.
/// </summary>
public enum StatementSuggestions
{
    /// <summary>There may be merchants the agent hasn't been asked about.</summary>
    Waiting,

    /// <summary>The agent was asked about every merchant that is new.</summary>
    Done,

    /// <summary>The model ran out of time twice in a row, so the lines still empty stay that way.</summary>
    Failed
}
