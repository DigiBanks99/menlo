using Menlo.Lib.Common;
using Shouldly;

namespace Menlo.Lib.Tests.Common;

/// <summary>
/// Tests for the shared rule on a required piece of text.
/// </summary>
public sealed class TextRuleTests
{
    [Test]
    public void GivenTextWithSpacesAroundIt_WhenTrimming_ThenItPassesTrimmed()
    {
        bool ok = TextRule.TryTrim("  Groceries ", 10, out string? trimmed);

        ok.ShouldBeTrue();
        trimmed.ShouldBe("Groceries");
    }

    [Test]
    public void GivenTextAtTheMaximum_WhenTrimming_ThenItPasses()
    {
        TextRule.TryTrim(new string('a', 5), 5, out string? trimmed).ShouldBeTrue();
        trimmed.ShouldBe("aaaaa");
    }

    [Test]
    public void GivenTextOverTheMaximumOnceTrimmed_WhenTrimming_ThenItFails()
    {
        TextRule.TryTrim(" aaaaaa ", 5, out string? trimmed).ShouldBeFalse();
        trimmed.ShouldBeNull();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public void GivenBlankText_WhenTrimming_ThenItFails(string? value)
    {
        TextRule.TryTrim(value, 5, out string? trimmed).ShouldBeFalse();
        trimmed.ShouldBeNull();
    }
}
