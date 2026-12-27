using System.Globalization;

namespace Menlo.Api.Tests.Statements;

/// <summary>
/// Makes up a statement and writes it as a PDF. Every shop, name and amount in it is invented, and so are the exact
/// positions of the columns.
/// </summary>
internal sealed class TestStatement
{
    public const string Password = "first-test-password";

    private const double DateLeft = 40;
    private const double DescriptionLeft = 80;
    private const double AmountRight = 430;
    private const double BalanceRight = 510;
    private const double ChargeRight = 570;
    private const double LineHeight = 13;
    private const double Top = 800;

    private readonly TestPdf _pdf = new();
    private readonly bool _isCheque;
    private double _y = Top;
    private decimal? _balance;

    private TestStatement(bool isCheque, string? period)
    {
        _isCheque = isCheque;
        Text("Made-up Bank");
        Text(isCheque ? "Cheque Account" : "Credit Card");
        if (period is not null)
        {
            Text(period);
        }

        Gap();
        Headings();
    }

    public static TestStatement Cheque(string? period = "Statement Period : 16 November 2026 to 15 December 2026") => new(isCheque: true, period);

    public static TestStatement Card(string? period = "Statement Period : 16 November 2026 to 15 December 2026") => new(isCheque: false, period);

    /// <summary>A short cheque account statement with a purchase, money in, a line that can't be read and a gap.</summary>
    public static TestStatement ChequeSample() => Cheque()
        .Row("20 Nov", "Corner Shop 485442*1234 18 Nov", "250.00", "1,750.00Cr")
        .Row("25 Nov", "Pay From Acme Widgets", "12,500.00Cr", "14,250.00Cr")
        .Row("28 Nov", "Smudged ####", null, null)
        .Row("01 Dec", "Monthly Fee", "99.00", "14,000.00Cr");

    /// <summary>Gives each row that comes without a balance the one that follows from the row before it.</summary>
    public TestStatement StartingAt(decimal balance)
    {
        _balance = balance;
        return this;
    }

    public TestStatement Row(string date, string description, string? amount, string? balance = null, string? charge = null)
    {
        if (_balance is { } before && amount is not null && balance is null)
        {
            decimal moved = decimal.Parse(amount.Replace("Cr", string.Empty, StringComparison.Ordinal), CultureInfo.InvariantCulture);
            _balance = amount.EndsWith("Cr", StringComparison.Ordinal) ? before + moved : before - moved;
            balance = _balance.Value.ToString("#,##0.00", CultureInfo.InvariantCulture) + "Cr";
        }

        _pdf.WriteAt(DateLeft, _y, date);
        _pdf.WriteAt(DescriptionLeft, _y, description);
        Ending(AmountRight, amount);
        Ending(BalanceRight, balance);
        Ending(ChargeRight, charge);
        _y -= LineHeight;
        return this;
    }

    public TestStatement Text(string text)
    {
        _pdf.WriteAt(DateLeft, _y, text);
        _y -= LineHeight;
        return this;
    }

    public TestStatement Gap()
    {
        _y -= 4 * LineHeight;
        return this;
    }

    public TestStatement NewPage(bool repeatHeadings = true)
    {
        _pdf.NewPage();
        _y = Top;
        if (repeatHeadings)
        {
            Headings();
        }

        return this;
    }

    public byte[] ToPdf(string? password = Password) => _pdf.ToArray(password);

    private void Headings()
    {
        if (!_isCheque)
        {
            CardHeadings();
            return;
        }

        _pdf.WriteAt(DateLeft, _y, "Date");
        _pdf.WriteAt(DescriptionLeft, _y, "Description");
        _pdf.WriteEndingAt(AmountRight, _y, "Amount");
        _pdf.WriteEndingAt(BalanceRight, _y, "Balance");
        _pdf.WriteEndingAt(ChargeRight, _y, "Charges");
        _y -= LineHeight;
    }

    // Stacked over two lines, with the middle one halfway between them
    private void CardHeadings()
    {
        _pdf.WriteAt(DateLeft, _y, "Tran");
        _pdf.WriteEndingAt(AmountRight, _y, "Straight");
        _pdf.WriteEndingAt(BalanceRight, _y, "Budget");
        _pdf.WriteAt(DescriptionLeft, _y - (LineHeight / 2), "Transaction Details");
        _y -= LineHeight;
        _pdf.WriteAt(DateLeft, _y, "Date");
        _pdf.WriteEndingAt(AmountRight, _y, "Facility");
        _pdf.WriteEndingAt(BalanceRight, _y, "Facility");
        _y -= LineHeight;
    }

    private void Ending(double right, string? text)
    {
        if (text is not null)
        {
            _pdf.WriteEndingAt(right, _y, text);
        }
    }
}
