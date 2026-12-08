using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// How the "Who it is for" filter reads the address and decides which lines it lets through.
/// </summary>
public sealed class BudgetWhoFilterTests
{
    private static readonly Guid Anna = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ChildA = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    public void TheFilterIsReadFromTheAddressInOneSpelling()
    {
        BudgetQuery query = BudgetQuery.From("2026", null, null, 2026, who: $"member:{Anna.ToString().ToUpperInvariant()}");

        query.Who.ShouldBe($"member:{Anna}");
    }

    [Test]
    [Arguments("household")]
    [Arguments("tag:22222222-2222-2222-2222-222222222222")]
    public void AFilterThatNamesSomeoneIsKept(string who)
    {
        BudgetWhoFilter.Normalise(who).ShouldBe(who);
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("everyone")]
    [Arguments("member:")]
    [Arguments("member:nobody")]
    [Arguments("tag:1")]
    public void AFilterThatNamesNoOneIsIgnored(string? who)
    {
        BudgetWhoFilter.Normalise(who).ShouldBeNull();
    }

    [Test]
    public void TheAddressKeepsTheFilter()
    {
        BudgetQuery query = new(2026, Who: "household");

        query.Url().ShouldBe("/budgets?year=2026&who=household");
    }

    [Test]
    public void EachKindOfBeneficiaryMatchesOnlyItsOwnFilter()
    {
        BeneficiaryDto household = new(Household: true);
        BeneficiaryDto member = new(MemberId: Anna);
        BeneficiaryDto tag = new(TagId: ChildA);

        BudgetWhoFilter.Matches("household", household).ShouldBeTrue();
        BudgetWhoFilter.Matches("household", member).ShouldBeFalse();
        BudgetWhoFilter.Matches($"member:{Anna}", member).ShouldBeTrue();
        BudgetWhoFilter.Matches($"member:{Anna}", tag).ShouldBeFalse();
        BudgetWhoFilter.Matches($"tag:{ChildA}", tag).ShouldBeTrue();
        BudgetWhoFilter.Matches($"tag:{ChildA}", household).ShouldBeFalse();
        BudgetWhoFilter.Matches($"tag:{Guid.NewGuid()}", tag).ShouldBeFalse();
    }
}
