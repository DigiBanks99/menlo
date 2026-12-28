using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.ValueObjects;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Menlo.Api.Statements;

/// <summary>
/// Where a row's choice comes from.
/// </summary>
public enum StatementChoiceSource
{
    /// <summary>Nothing is known about it.</summary>
    Nothing,

    /// <summary>The member made it.</summary>
    Member,

    /// <summary>One payment typed in by hand is the same money.</summary>
    TypedPayment,

    /// <summary>The money moved between the household's own accounts.</summary>
    OwnAccounts,

    /// <summary>It is what the merchant's last row or payment was.</summary>
    Earlier,

    /// <summary>The agent suggests its line, because the merchant is new.</summary>
    Suggested
}

/// <summary>
/// A payment that was typed in by hand, or saved from a receipt, and could be the same money as a row.
/// </summary>
/// <param name="Id">The payment.</param>
/// <param name="Date">Its date.</param>
/// <param name="Amount">Its amount.</param>
/// <param name="MemberId">The member it is on.</param>
/// <param name="Payment">What it is and where it goes.</param>
public sealed record TypedPayment(PaymentId Id, DateOnly Date, Money Amount, UserId MemberId, StatementRowChoice.Payment Payment);

/// <summary>
/// One row under review.
/// </summary>
/// <param name="Row">The row.</param>
/// <param name="Choice">What the row will be when it is confirmed, chosen or proposed. Null for a decided or unread row.</param>
/// <param name="Source">Where the choice comes from.</param>
/// <param name="Matches">The payments that could be the same money, closest date first.</param>
/// <param name="HasBudget">Whether the row's year has a budget.</param>
public sealed record StatementRowReview(
    StatementRow Row,
    StatementRowChoice? Choice,
    StatementChoiceSource Source,
    IReadOnlyList<TypedPayment> Matches,
    bool HasBudget)
{
    /// <summary>Whether confirming decides the row.</summary>
    public bool IsReady => Choice switch
    {
        StatementRowChoice.Payment payment => payment.Splits.Count > 0,
        null => false,
        _ => true
    };

    /// <summary>Whether nothing is known about the row's merchant and the agent hasn't been asked about it.</summary>
    public bool IsNewMerchant => Source == StatementChoiceSource.Nothing
        && Matches.Count == 0
        && Choice is StatementRowChoice.Payment
        && Row is { WasAskedAbout: false, Merchant: { IsEmpty: false } };

    /// <summary>Whether a member has to look at the row: it isn't ready, or its balance doesn't follow.</summary>
    public bool NeedsAttention => !Row.IsDecided && (!IsReady || Row.BalanceFollows == false);
}

/// <summary>
/// A statement's rows with what confirming would do to each.
/// </summary>
/// <param name="Statement">The statement, with its rows.</param>
/// <param name="Rows">The rows, in statement order.</param>
public sealed record StatementReview(Statement Statement, IReadOnlyList<StatementRowReview> Rows)
{
    /// <summary>How many payments confirming records.</summary>
    public int ToRecord => Rows.Count(row => row.IsReady && row.Choice is StatementRowChoice.Payment);

    /// <summary>How many of those are on a line the agent suggested and the member hasn't touched.</summary>
    public int Suggested => Rows.Count(row => row is { IsReady: true, Source: StatementChoiceSource.Suggested });

    /// <summary>How many rows confirming matches with a payment that is already there.</summary>
    public int ToMatch => Rows.Count(row => row.Choice is StatementRowChoice.SameAs);

    /// <summary>How many rows confirming leaves out of the budget.</summary>
    public int ToLeaveOut => Rows.Count(row => row.Choice is StatementRowChoice.NotAPayment);

    /// <summary>
    /// What confirming would do, in short. It goes with the Confirm button and comes back with it, so a confirm never does
    /// something else than what the member was shown.
    /// </summary>
    public string Token
    {
        get
        {
            StringBuilder plan = new();
            plan.Append(CultureInfo.InvariantCulture, $"{Statement.Version}");
            foreach (StatementRowReview row in Rows.Where(row => row.IsReady))
            {
                plan.Append(CultureInfo.InvariantCulture, $"|{row.Row.Position}:");
                switch (row.Choice)
                {
                    case StatementRowChoice.SameAs same:
                        plan.Append(CultureInfo.InvariantCulture, $"same {same.PaymentId.Value}");
                        break;
                    case StatementRowChoice.Payment payment:
                        plan.Append(CultureInfo.InvariantCulture, $"{payment.Kind} {payment.Note}");
                        foreach (StatementRowTarget split in payment.Splits)
                        {
                            plan.Append(CultureInfo.InvariantCulture, $" {split.LineId?.Value ?? split.CategoryId?.Value} {split.Amount.Amount}");
                        }

                        break;
                }
            }

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(plan.ToString())))[..16];
        }
    }

    /// <summary>One row, or null when there is no such row.</summary>
    /// <param name="position">The row's place on the statement.</param>
    public StatementRowReview? Row(int position) => Rows.FirstOrDefault(row => row.Row.Position == position);
}
