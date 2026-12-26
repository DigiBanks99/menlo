namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The plan's change a removal takes off its line. Create one with <see cref="InMonth"/> or <see cref="WithId"/>.
/// </summary>
/// <param name="Kind">What kind of change it is.</param>
/// <param name="Month">The month, from 1 to 12, of an override or an event amount; empty for the other kinds.</param>
/// <param name="Id">The ID of a yearly change, a seasonal variation, a conditional change, a triggered who-pays change or a
/// triggered rental share; empty for the other kinds.</param>
public sealed record RemovedChange(ProposalChangeKind Kind, int? Month, Guid? Id)
{
    /// <summary>An override or an event amount, which a line has one of in a month.</summary>
    public static RemovedChange InMonth(ProposalChangeKind kind, int month) => new(kind, month, null);

    /// <summary>A yearly change, a seasonal variation, a conditional change, a triggered who-pays change or a triggered
    /// rental share, which a line can have several of.</summary>
    public static RemovedChange WithId(ProposalChangeKind kind, Guid id) => new(kind, null, id);
}
