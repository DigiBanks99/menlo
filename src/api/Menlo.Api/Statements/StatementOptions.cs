namespace Menlo.Api.Statements;

/// <summary>
/// Settings for reading statements.
/// </summary>
public sealed class StatementOptions
{
    public const string SectionName = "Menlo:Statements";

    /// <summary>
    /// The passwords that open the household's statement PDFs, usually one per member. Each is tried in turn, and blank
    /// ones are ignored. Never log them.
    /// </summary>
    public IReadOnlyList<string> Passwords { get; init; } = [];
}
