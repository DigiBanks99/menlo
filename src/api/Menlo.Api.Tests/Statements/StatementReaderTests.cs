using CSharpFunctionalExtensions;
using Menlo.Api.Statements;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Globalization;
using UglyToad.PdfPig.Exceptions;

namespace Menlo.Api.Tests.Statements;

/// <summary>
/// Reading made-up statements of both layouts from their PDFs.
/// </summary>
public sealed class StatementReaderTests
{
    private static readonly UserId Member = UserId.NewId();

    private static Result<StatementReading, StatementError> Read(byte[] pdf, params string[] passwords) =>
        Read(pdf, NullLogger<StatementReader>.Instance, passwords);

    private static Result<StatementReading, StatementError> Read(byte[] pdf, ILogger<StatementReader> logger, params string[] passwords) =>
        new StatementReader(Options.Create(new StatementOptions { Passwords = passwords }), logger).Read(pdf);

    private static StatementReading Read(TestStatement statement) => Read(statement.ToPdf(), TestStatement.Password).Value;

    private static Statement Import(TestStatement statement)
    {
        StatementReading reading = Read(statement);
        return Statement.Import(Member, reading.Layout, reading.Period, reading.Rows, Member, DateTimeOffset.UnixEpoch).Value;
    }

    // A row in one line: "18/11 Corner Shop -250.00 =1750.00", or "? " and the text of an unread one
    private static string Show(ReadStatementRow row) => row switch
    {
        ReadStatementRow.Read read => string.Create(
            CultureInfo.InvariantCulture,
            $"{read.Day.Day:00}/{read.Day.Month:00} {read.Description} {(read.Direction == StatementDirection.MoneyIn ? '+' : '-')}{read.Amount.Amount}{(read.BalanceAfter is { } balance ? $" ={balance.Amount}" : string.Empty)}"),
        ReadStatementRow.Unread unread => $"? {unread.Text}",
        _ => throw new ArgumentOutOfRangeException(nameof(row))
    };

    [Test]
    public void AChequeAccountStatementIsRead()
    {
        StatementReading reading = Read(TestStatement.Cheque()
            .Text("Opening Balance 2,000.00 Cr")
            .Row("20 Nov", "Corner Shop 485442*1234 18 Nov", "250.00", "1,750.00Cr", "3.50")
            .Row("25 Nov", "Pay From Acme Widgets", "12,500.00Cr", "14,250.00Cr")
            .Row("26 Nov", "Transfer To Unit 7", "1 250.00", "13 000.00 Cr")
            .Row("30 Nov", "Monthly Account Fee", "99.00", "12,901.00Cr")
            .Row("30 Nov", "Interest On Credit Balance", "4.20Cr", "12,905.20Cr")
            .Text("Closing Balance 12,905.20 Cr")
            .Text("Turnover for the statement 1,234.00"));

        ItShouldKnowTheLayoutAndTheDays();
        ItShouldReadEveryRow();

        void ItShouldKnowTheLayoutAndTheDays()
        {
            reading.Layout.ShouldBe(StatementLayout.ChequeAccount);
            reading.Period.ShouldBe(StatementPeriod.Create(new DateOnly(2026, 11, 16), new DateOnly(2026, 12, 15)).Value);
        }

        void ItShouldReadEveryRow() => reading.Rows.Select(Show).ShouldBe(
        [
            "18/11 Corner Shop -250.00 =1750.00",
            "25/11 Pay From Acme Widgets +12500.00 =14250.00",
            "26/11 Transfer To Unit 7 -1250.00 =13000.00",
            "30/11 Monthly Account Fee -99.00 =12901.00",
            "30/11 Interest On Credit Balance +4.20 =12905.20"
        ]);
    }

    [Test]
    public void ACreditCardStatementIsRead()
    {
        StatementReading reading = Read(TestStatement.Card()
            .Text("Card No. 485442*1234")
            .Row("18 Nov", "Corner Shop", "250.00")
            .Text("Foreign Amount: 1 012.50")
            .Row("19 Nov", "Garden Centre 0123456789", "1 499.90")
            .Row("20 Nov", "Unit 12", "345.00")
            .Row("21 Nov", "Total Garage", "12,345.00")
            .Row("30 Nov", "Interest", "15.25")
            .Row("30 Nov", "Card Fee", "60.00")
            .Text("Card Total 14 515.15")
            .Row("30 Nov", "Interest On Credit Balance", "0.05Cr")
            .Row("01 Dec", "Payment From Unit 7", "15 000.00Cr")
            .Row("01 Dec", "Marked As Owed", "10.00Dr")
            .Row("02 Dec", "On The Budget Facility", null, "900.00")
            .NewPage()
            .Row("03 Dec", "Bakery", "20.00"));

        ItShouldKnowTheLayout();
        ItShouldReadMoneyInAndOutAndNotGuessAtTheRest();

        void ItShouldKnowTheLayout() => reading.Layout.ShouldBe(StatementLayout.CreditCard);

        void ItShouldReadMoneyInAndOutAndNotGuessAtTheRest() => reading.Rows.Select(Show).ShouldBe(
        [
            "18/11 Corner Shop -250.00",
            "19/11 Garden Centre 0123456789 -1499.90",
            "20/11 Unit 12 -345.00",
            "21/11 Total Garage -12345.00",
            "30/11 Interest -15.25",
            "30/11 Card Fee -60.00",
            "30/11 Interest On Credit Balance +0.05",
            "01/12 Payment From Unit 7 +15000.00",
            "? 01 Dec Marked As Owed 10.00Dr",
            "? 02 Dec On The Budget Facility 900.00",
            "03/12 Bakery -20.00"
        ]);
    }

    [Test]
    [Arguments("Corner Shop 485442*1234 18 Nov", "18/11 Corner Shop")]
    [Arguments("18 Nov Corner Shop", "18/11 Corner Shop")]
    [Arguments("Corner Shop 5412 34** **** 1234 18 Nov", "18/11 Corner Shop")]
    [Arguments("Corner Shop **** **** **** 1234", "20/11 Corner Shop")]
    [Arguments("Corner Shop 5412XXXXXXXX1234", "20/11 Corner Shop")]
    [Arguments("Pay*Corner Shop 18", "20/11 Pay*Corner Shop 18")]
    [Arguments("Rent 01 Dec", "20/11 Rent 01 Dec")]
    public void ADescriptionHoldsNoCardNumberAndThePurchaseDateIsTheRowsDate(string printed, string read) =>
        Show(Read(TestStatement.Cheque().Row("20 Nov", printed, "250.00", "1,750.00Cr")).Rows.Single())
            .ShouldBe($"{read} -250.00 =1750.00");

    [Test]
    public void AnUnreadRowHoldsNoCardNumber() =>
        Show(Read(TestStatement.Cheque().Row("20 Nov", "Corner Shop 485442*1234", null)).Rows.Single())
            .ShouldBe("? 20 Nov Corner Shop");

    [Test]
    public void EveryLineOfTheTableIsARowOrAnUnreadRow()
    {
        StatementReading reading = Read(TestStatement.Cheque()
            .Row("20 Nov", "Corner Shop", "250.00", "1,750.00Cr")
            .Text("a second line of something")
            .Row("21 Nov", "No Balance", "10.00")
            .Row("22 Nov", "Nothing", "0.00", "1,750.00Cr")
            .Row("23 Nov", "Bakery", "50.00", "1,700.00Cr")
            .Text("the last line gone wrong")
            .Gap()
            .Text("Page 1 of 2")
            .Text("Words at the foot of the page")
            .NewPage()
            .Row("24 Nov", "Butcher", "100.00", "1,600.00Cr")
            .NewPage(repeatHeadings: false)
            .Text("Words at the head of the page")
            .Gap()
            .Row("25 Nov", "Market", "100.00", "1,500.00Cr")
            .Text("Closing Balance 1,500.00Cr")
            .Text("Words after the table"));

        reading.Rows.Select(Show).ShouldBe(
        [
            "20/11 Corner Shop -250.00 =1750.00",
            "? a second line of something",
            "? 21 Nov No Balance 10.00",
            "? 22 Nov Nothing 0.00 1,750.00Cr",
            "23/11 Bakery -50.00 =1700.00",
            "? the last line gone wrong",
            "24/11 Butcher -100.00 =1600.00",
            "25/11 Market -100.00 =1500.00"
        ]);
    }

    [Test]
    public void ADatedLineAfterTheClosingBalanceIsStillARow() =>
        Read(TestStatement.Cheque()
                .Row("20 Nov", "Corner Shop", "250.00", "1,750.00Cr")
                .Text("Closing Balance 1,750.00Cr")
                .Row("21 Nov", "Bakery", "50.00", "1,700.00Cr"))
            .Rows.Count.ShouldBe(2);

    [Test]
    public void AStatementOverNewYearGivesEachRowItsYear()
    {
        Statement statement = Import(TestStatement.Card("Statement Period : 16 December 2026 to 15 January 2027")
            .Row("14 Dec", "Bought Before", "10.00")
            .Row("31 Dec", "Old Year", "20.00")
            .Row("02 Jan", "New Year", "30.00"));

        statement.Rows.Select(row => row.Date).ShouldBe([new(2026, 12, 14), new(2026, 12, 31), new(2027, 1, 2)]);
    }

    [Test]
    public void AMissingRowMakesTheNextBalanceNotFollow()
    {
        Statement statement = Import(TestStatement.Cheque()
            .Row("20 Nov", "Corner Shop", "250.00", "1,750.00Cr")
            .Row("21 Nov", "Bakery", "50.00", "1,700.00Cr")
            .Row("23 Nov", "Butcher", "100.00", "1,500.00Cr")
            .Row("24 Nov", "Market", "2,000.00", "500.00"));

        ItShouldFlagOnlyTheRowAfterTheGap();
        ItShouldReadAnUnmarkedBalanceAsOverdrawn();

        void ItShouldFlagOnlyTheRowAfterTheGap() => statement.Rows.Select(row => row.BalanceFollows).ShouldBe([null, true, false, true]);

        void ItShouldReadAnUnmarkedBalanceAsOverdrawn() => statement.Rows[3].BalanceAfter!.Value.Amount.ShouldBe(-500m);
    }

    [Test]
    [Arguments("Statement Period : 16 November 2026 to 15 December 2026")]
    [Arguments("Statement Period 16 Nov 2026 - 15 Dec 2026")]
    [Arguments("Period: 2026/11/16 to 2026/12/15")]
    [Arguments("16/11/2026 to 15/12/2026")]
    public void TheDaysCoveredAreFound(string printed) =>
        Read(TestStatement.Card(printed).Row("20 Nov", "Corner Shop", "10.00")).Period
            .ShouldBe(StatementPeriod.Create(new DateOnly(2026, 11, 16), new DateOnly(2026, 12, 15)).Value);

    [Test]
    [Arguments(null)]
    [Arguments("Statement Date : 15 December 2026")]
    [Arguments("Rates 1 January 2026 to 31 March 2026 and 1 April 2026 to 30 June 2026")]
    [Arguments("Statement Period : 31 November 2026 to 15 December 2026")]
    [Arguments("Statement Period : 15 December 2026 to 16 November 2026")]
    public void TheDaysCoveredAreNotGuessed(string? printed) =>
        Read(TestStatement.Card(printed).Row("20 Nov", "Corner Shop", "10.00")).Period.ShouldBeNull();

    [Test]
    public void EachPasswordIsTriedInTurn() =>
        Read(TestStatement.ChequeSample().ToPdf("second"), "first", " ", "second").IsSuccess.ShouldBeTrue();

    [Test]
    public void AnUnlockedStatementNeedsNoPassword() =>
        Read(TestStatement.ChequeSample().ToPdf(password: null)).IsSuccess.ShouldBeTrue();

    [Test]
    public void AFileThatIsNoStatementIsRefused()
    {
        byte[] locked = TestStatement.ChequeSample().ToPdf();
        TestPdf letter = new();
        letter.WriteAt(40, 800, "Dear reader");

        Read(locked, "wrong").Error.ShouldBeOfType<WrongStatementPasswordError>();
        Read(locked).Error.ShouldBeOfType<NoStatementPasswordError>();
        Read("a text file"u8.ToArray(), "any").Error.ShouldBeOfType<NotAPdfError>();
        Read("%PDF-1.4 and then nothing"u8.ToArray(), "any").Error.ShouldBeOfType<NotAPdfError>();
        Read(TestStatement.ChequeSample().ToPdf(password: null)[..600]).Error.ShouldBeOfType<NotAPdfError>();
        Read(letter.ToArray(password: null)).Error.ShouldBeOfType<UnknownStatementLayoutError>();
        Read(TestStatement.Card()).Rows.ShouldBeEmpty();
    }

    [Test]
    public void AnErrorOfPdfPigIsLoggedInFull()
    {
        RecordingLogger logger = new();

        Read(TestStatement.ChequeSample().ToPdf(password: null)[..600], logger);
        Read(TestStatement.ChequeSample().ToPdf(), logger, "a wrong password");
        Read(TestStatement.ChequeSample().ToPdf(password: null), logger);

        logger.Entries.Count.ShouldBe(2);
        ItShouldLogTheDamagedFile();
        ItShouldLogTheLockedFileWithoutThePassword();

        void ItShouldLogTheDamagedFile()
        {
            logger.Entries[0].Level.ShouldBe(LogLevel.Error);
            logger.Entries[0].Exception.ShouldNotBeNull().StackTrace.ShouldNotBeNull().ShouldContain("UglyToad.PdfPig");
        }

        void ItShouldLogTheLockedFileWithoutThePassword()
        {
            logger.Entries[1].Level.ShouldBe(LogLevel.Warning);
            logger.Entries[1].Exception.ShouldBeOfType<PdfDocumentEncryptedException>().ToString().ShouldNotContain("a wrong password");
        }
    }

    private sealed class RecordingLogger : ILogger<StatementReader>
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, exception));
    }
}
