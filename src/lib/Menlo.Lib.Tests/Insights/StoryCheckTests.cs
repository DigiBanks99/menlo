using Menlo.Lib.Insights;
using Shouldly;

namespace Menlo.Lib.Tests.Insights;

/// <summary>
/// Which texts of the model may be shown. Groceries rose from R 4 600 to R 5 200 a month, and Take-aways cost less.
/// </summary>
public sealed class StoryCheckTests
{
    private static readonly StoryFacts Facts = new(
        [
            "This is about 2028 so far.",
            "The 9 months that count are January to September.",
            "Groceries cost R\u00a05\u00a0200 a month, R\u00a0600 more than a year ago. That is 13%, and inflation was 4.5%.",
            "A year before it was R\u00a04\u00a0600 a month.",
            "Most of the rise is in Wilma's payments.",
            "Its plan went up by 5% in July, because of \"New school\".",
            "Take-aways cost R\u00a0800 a month, R\u00a0100 less than a year before.",
            "You keep paying SHOP 24 Sixty60 without a line for it, in 3 of the last 4 months."
        ],
        ["Groceries", "Food", "Wilma", "New school", "Take-aways", "SHOP 24 Sixty60"],
        [
            new FigureMove("R\u00a05\u00a0200", true, "R\u00a04\u00a0600"),
            new FigureMove("R\u00a0600", true),
            new FigureMove("13%", true),
            new FigureMove("R\u00a0100", false)
        ]);

    private static readonly WrittenText Good = new(
        "Groceries take more of your money",
        "Groceries cost R 5 200 a month, up from R 4 600 a year ago.",
        "That is 13% more, while inflation was 4.5%. Most of it is in Wilma's payments.",
        ["Food prices may have gone up faster than others"],
        ["Looking at what a week of food costs"]);

    [Test]
    public void AGoodTextIsAccepted() => StoryCheck.Check(Good, Facts).ShouldBeNull();

    [Test]
    [Arguments("They cost R5 200 a month.")]
    [Arguments("They cost R5200 a month.")]
    [Arguments("They cost R\u00a05\u00a0200 a month.")]
    [Arguments("They cost R 5\u202f200.00 a month.")]
    [Arguments("Inflation was 4.5 %.")]
    [Arguments("Inflation was 4.50%.")]
    [Arguments("Inflation was 4.5 percent.")]
    [Arguments("Inflation was 4.5 per cent, and the rise is 13%.")]
    [Arguments("It is in January, July and September of 2028.")]
    [Arguments("You paid them in 3 of the last 4 months.")]
    [Arguments("You paid them in three of the last four months.")]
    [Arguments("The nine months since January say so.")]
    [Arguments("One of them is Wilma's.")]
    [Arguments("Menlo knows of the new school.")]
    [Arguments("You keep paying Shop 24 Sixty60 (and other shops).")]
    [Arguments("They went from R 4 600 to R 5 200.")]
    [Arguments("Groceries rose, but take-aways cost R 100 less.")]
    [Arguments("Groceries went up by R 600 and take-aways went down by R 100.")]
    [Arguments("It rose by R 600. \"Food\" is most of it! Is it the price?")]
    [Arguments("You may need more, and over the year it adds up to a lot.")]
    public void FiguresMonthsAndNamesOfTheFactsAreAccepted(string sentence) =>
        StoryCheck.Check(Good with { Sentence = sentence }, Facts)?.Explanation.ShouldBeNull();

    [Test]
    [Arguments("They cost R 5 300 a month.")]
    [Arguments("They cost R 5,200 a month.")]
    [Arguments("They cost R 5.2k a month.")]
    [Arguments("They cost R5k a month.")]
    [Arguments("They cost R 5 million a month.")]
    [Arguments("They cost 5 200 a month.")]
    [Arguments("They cost R -600 more.")]
    [Arguments("They changed by -13%.")]
    [Arguments("That is R 13 more.")]
    [Arguments("That is 13 more.")]
    [Arguments("That is 14%.")]
    [Arguments("Inflation was 4,5%.")]
    [Arguments("It is so since 2027.")]
    [Arguments("It is so in 5 of the months.")]
    [Arguments("It is so in five of the months.")]
    [Arguments("It is so in twelve months.")]
    [Arguments("They cost five thousand rand.")]
    [Arguments("They rose twice as fast as inflation.")]
    [Arguments("They doubled.")]
    [Arguments("They take a third of your money.")]
    [Arguments("They take \u00bd of your money.")]
    [Arguments("They cost R \u0665 a month.")]
    public void AFigureThatIsNotInTheFactsIsRefused(string sentence) => ReasonFor(Good with { Sentence = sentence }).ShouldBe(StoryRefusalReason.Figure);

    [Test]
    [Arguments("You buy most of it at Woolworths.")]
    [Arguments("Most of it is Sipho's.")]
    [Arguments("You pay shops, e.g. Woolworths, more.")]
    [Arguments("You buy an iPhone every month.")]
    [Arguments("It is every Monday.")]
    [Arguments("They cost more \u5728 the shops.")]
    public void ANameThatIsNotInTheFactsIsRefused(string sentence) => ReasonFor(Good with { Sentence = sentence }).ShouldBe(StoryRefusalReason.Name);

    [Test]
    [Arguments("They fell by R 600 a month.")]
    [Arguments("They are 13% lower than before.")]
    [Arguments("Groceries went down to R 5 200 a month, but take-aways rose.")]
    [Arguments("They went from R 5 200 to R 4 600 a month.")]
    [Arguments("Take-aways cost R 100 more than a year ago.")]
    [Arguments("Take-aways went up by R 100.")]
    public void AFigureThatWentTheOtherWayIsRefused(string sentence) => ReasonFor(Good with { Sentence = sentence }).ShouldBe(StoryRefusalReason.Direction);

    [Test]
    public void ARiseOrAFallWithoutAFigureMustBeInTheFactsToo()
    {
        StoryFacts nothing = new(["Groceries cost R 5 200."], ["Groceries"], []);
        StoryFacts onlyUp = nothing with { Moves = [new FigureMove("R 5 200", true)] };
        StoryFacts onlyDown = nothing with { Moves = [new FigureMove("R 5 200", false)] };
        WrittenText falls = new("Groceries dropped", "It is so this year.", "It is good news.", [], []);
        WrittenText rises = falls with { Title = "Groceries climbed" };

        ReasonFor(falls, onlyUp).ShouldBe(StoryRefusalReason.Direction);
        ReasonFor(rises, onlyUp).ShouldBeNull();
        ReasonFor(rises, onlyDown).ShouldBe(StoryRefusalReason.Direction);
        ReasonFor(falls, onlyDown).ShouldBeNull();
        ReasonFor(falls, Facts).ShouldBeNull();
        ReasonFor(falls, nothing).ShouldBe(StoryRefusalReason.Direction);
        ReasonFor(rises, nothing).ShouldBe(StoryRefusalReason.Direction);
        ReasonFor(rises, nothing with { Facts = ["Groceries keep going up."] }).ShouldBeNull();
        ReasonFor(rises with { PossibleCauses = ["A discount fell away"], Options = ["Getting the cost to go down"] }, onlyUp).ShouldBeNull();
    }

    [Test]
    [Arguments("You must buy less.")]
    [Arguments("You should buy less.")]
    [Arguments("Perhaps you really should buy less.")]
    [Arguments("To stay on plan you need  to buy less.")]
    public void ATextThatTellsTheHouseholdWhatToDoIsRefused(string text)
    {
        ReasonFor(Good with { Meaning = text }).ShouldBe(StoryRefusalReason.TellsWhatToDo);
        ReasonFor(Good with { Options = [text] }).ShouldBe(StoryRefusalReason.TellsWhatToDo);
    }

    [Test]
    public void APartThatIsEmptyIsRefused()
    {
        ReasonFor(Good with { Title = " " }).ShouldBe(StoryRefusalReason.Empty);
        ReasonFor(Good with { Sentence = string.Empty }).ShouldBe(StoryRefusalReason.Empty);
        ReasonFor(Good with { Meaning = string.Empty }).ShouldBe(StoryRefusalReason.Empty);
        ReasonFor(Good with { PossibleCauses = [string.Empty] }).ShouldBe(StoryRefusalReason.Empty);
        ReasonFor(Good with { Options = ["Waiting", string.Empty] }).ShouldBe(StoryRefusalReason.Empty);
        ReasonFor(Good with { PossibleCauses = [], Options = [] }).ShouldBeNull();
    }

    [Test]
    public void APartThatIsLongerThanItsLimitIsRefused()
    {
        ReasonFor(Good with { Title = Long(80) }).ShouldBeNull();
        ReasonFor(Good with { Title = Long(81) }).ShouldBe(StoryRefusalReason.TooLong);
        ReasonFor(Good with { Sentence = Long(200) }).ShouldBeNull();
        ReasonFor(Good with { Sentence = Long(201) }).ShouldBe(StoryRefusalReason.TooLong);
        ReasonFor(Good with { Meaning = Long(400) }).ShouldBeNull();
        ReasonFor(Good with { Meaning = Long(401) }).ShouldBe(StoryRefusalReason.TooLong);
        ReasonFor(Good with { Options = [Long(120), Long(120), Long(120)] }).ShouldBeNull();
        ReasonFor(Good with { Options = [Long(121)] }).ShouldBe(StoryRefusalReason.TooLong);
        ReasonFor(Good with { Options = ["a", "b", "c", "d"] }).ShouldBe(StoryRefusalReason.TooLong);
        ReasonFor(Good with { PossibleCauses = [Long(121)] }).ShouldBe(StoryRefusalReason.TooLong);
        ReasonFor(Good with { PossibleCauses = ["a", "b", "c", "d"] }).ShouldBe(StoryRefusalReason.TooLong);

        static string Long(int length) => new('a', length);
    }

    [Test]
    public void EveryPartIsChecked()
    {
        const string Wrong = "It is R 1 more";

        ReasonFor(Good with { Title = Wrong }).ShouldBe(StoryRefusalReason.Figure);
        ReasonFor(Good with { Meaning = Wrong }).ShouldBe(StoryRefusalReason.Figure);
        ReasonFor(Good with { PossibleCauses = [Wrong] }).ShouldBe(StoryRefusalReason.Figure);
        ReasonFor(Good with { Options = [Wrong] }).ShouldBe(StoryRefusalReason.Figure);
    }

    [Test]
    public void TheExplanationSaysWhatIsWrong() =>
        StoryCheck.Check(Good with { Sentence = "They cost R 5 300 a month." }, Facts)!.Explanation.ShouldBe("\"R 5 300\" isn't a figure of the facts.");

    private static StoryRefusalReason? ReasonFor(WrittenText text, StoryFacts? facts = null) => StoryCheck.Check(text, facts ?? Facts)?.Reason;
}
