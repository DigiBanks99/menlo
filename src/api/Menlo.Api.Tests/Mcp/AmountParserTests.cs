using Menlo.Api.Mcp;
using ModelContextProtocol;

namespace Menlo.Api.Tests.Mcp;

/// <summary>Amounts the tools are given as decimal strings in rands.</summary>
public sealed class AmountParserTests
{
    [Test]
    [Arguments("2200", 2200.00)]
    [Arguments("2200.5", 2200.50)]
    [Arguments("2200.50", 2200.50)]
    [Arguments("0", 0)]
    public void GivenAnAmountInRandsAndCents_WhenParsing(string text, double expected)
    {
        decimal amount = AmountParser.Parse(text);

        ItShouldReadTheExactAmount();

        void ItShouldReadTheExactAmount() => amount.ShouldBe((decimal)expected);
    }

    [Test]
    [Arguments("2200.505")]
    [Arguments("-1")]
    [Arguments("abc")]
    [Arguments("")]
    [Arguments("1,000.00")]
    public void GivenAnAmountThatIsNotRandsAndCents_WhenParsing(string text)
    {
        Action parse = () => AmountParser.Parse(text);

        ItShouldBeRefused();

        void ItShouldBeRefused() => parse.ShouldThrow<McpException>();
    }
}
