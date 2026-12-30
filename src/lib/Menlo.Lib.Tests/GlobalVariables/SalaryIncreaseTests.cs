using CSharpFunctionalExtensions;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.Entities;
using Menlo.Lib.GlobalVariables.Errors;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Shouldly;
using System.Text.Json;

namespace Menlo.Lib.Tests.GlobalVariables;

public sealed class SalaryIncreaseTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();

    private static MonthlyIncrease Increase(UserId member, int month, decimal percent) => MonthlyIncrease.Create(member, month, percent).Value;

    [Test]
    [Arguments(1, -100, null)]
    [Arguments(12, 100, null)]
    [Arguments(7, 5.25, null)]
    [Arguments(0, 5, typeof(InvalidMonthError))]
    [Arguments(13, 5, typeof(InvalidMonthError))]
    [Arguments(7, 0, typeof(ZeroIncreaseError))]
    [Arguments(7, -100.01, typeof(InvalidPercentageError))]
    [Arguments(7, 100.01, typeof(InvalidPercentageError))]
    [Arguments(7, 5.125, typeof(InvalidPercentageError))]
    public void AnIncreaseHasAMonthAndAPercentageThatIsntZero(int month, decimal percent, Type? error)
    {
        Result<MonthlyIncrease, GlobalVariableError> increase = MonthlyIncrease.Create(Anna, month, percent);

        increase.IsSuccess.ShouldBe(error is null);
        if (error is null)
        {
            increase.Value.Month.ShouldBe(month);
            increase.Value.Percent.ShouldBe(percent);
        }
        else
        {
            increase.Error.ShouldBeOfType(error);
        }
    }

    [Test]
    public void ItNeedsAtLeastOneIncrease() =>
        SalaryIncrease.Create([]).Error.ShouldBeOfType<NoIncreasesError>();

    [Test]
    public void AMemberHasAMonthOnlyOnceButTwoMembersCanShareIt()
    {
        MonthTwiceError twice = SalaryIncrease.Create([Increase(Anna, 7, 5m), Increase(Anna, 7, 6m)]).Error.ShouldBeOfType<MonthTwiceError>();

        twice.Member.ShouldBe(Anna);
        twice.Month.ShouldBe(7);
        twice.Message.ShouldBe("July is here twice. Choose another month.");
        SalaryIncrease.Create([Increase(Anna, 7, 5m), Increase(Ben, 7, 6m)]).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ForGivesThePercentageOfAMemberInAMonthOrNone()
    {
        SalaryIncrease salary = SalaryIncrease.Create([Increase(Anna, 7, 6m), Increase(Anna, 1, 5m), Increase(Ben, 3, 4m)]).Value;

        salary.For(Anna, 1).ShouldBe(5m);
        salary.For(Anna, 7).ShouldBe(6m);
        salary.For(Ben, 3).ShouldBe(4m);
        salary.For(Anna, 3).ShouldBeNull();
        salary.For(UserId.NewId(), 1).ShouldBeNull();
        salary.Increases.Where(increase => increase.Member == Anna).Select(increase => increase.Month).ShouldBe([1, 7]);
    }

    [Test]
    public void TheOrderOfTheIncreasesDoesntMatter()
    {
        SalaryIncrease one = SalaryIncrease.Create([Increase(Anna, 1, 5m), Increase(Ben, 3, 4m)]).Value;
        SalaryIncrease same = SalaryIncrease.Create([Increase(Ben, 3, 4m), Increase(Anna, 1, 5m)]).Value;

        same.ShouldBe(one);
        same.GetHashCode().ShouldBe(one.GetHashCode());
        SalaryIncrease.Create([Increase(Anna, 1, 5m)]).Value.ShouldNotBe(one);
    }

    [Test]
    public void TheJsonHasThePercentageOfEachMonthForEachMember()
    {
        SalaryIncrease salary = SalaryIncrease.Create([Increase(Anna, 7, 6m), Increase(Anna, 1, 5.5m)]).Value;

        string json = JsonSerializer.Serialize(salary, JsonSerializerOptions.Web);

        json.ShouldBe("{\"members\":{\"" + Anna + "\":{\"1\":5.5,\"7\":6}}}");
        JsonSerializer.Deserialize<SalaryIncrease>(json, JsonSerializerOptions.Web).ShouldBe(salary);
        GlobalVariableValue.Create(salary, new DateOnly(2027, 1, 1)).Value.Value.ShouldBe(salary);
    }
}
