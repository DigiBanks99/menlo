using CSharpFunctionalExtensions;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Entities;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.GlobalVariables;

public sealed class GlobalVariableTests
{
    [Test]
    [Arguments(0, true)]
    [Arguments(10.25, true)]
    [Arguments(100, true)]
    [Arguments(-0.01, false)]
    [Arguments(100.01, false)]
    [Arguments(10.255, false)]
    public void AnInterestRateIsFrom0To100WithAtMostTwoDecimals(decimal percent, bool allowed)
    {
        Result<InterestRate, GlobalVariableError> rate = InterestRate.Create(percent);

        rate.IsSuccess.ShouldBe(allowed);
        if (allowed)
        {
            rate.Value.Percent.ShouldBe(percent);
        }
        else
        {
            rate.Error.ShouldBeOfType<InvalidPercentageError>().Message.ShouldBe("Enter a percentage from 0 to 100, with at most two decimals.");
        }
    }

    [Test]
    [Arguments(-100, true)]
    [Arguments(-0.5, true)]
    [Arguments(0, true)]
    [Arguments(100, true)]
    [Arguments(-100.01, false)]
    [Arguments(100.01, false)]
    [Arguments(4.123, false)]
    public void AnInflationRateIsFromMinus100To100WithAtMostTwoDecimals(decimal percent, bool allowed)
    {
        Result<InflationRate, GlobalVariableError> rate = InflationRate.Create(percent);

        rate.IsSuccess.ShouldBe(allowed);
        if (allowed)
        {
            rate.Value.Percent.ShouldBe(percent);
        }
        else
        {
            rate.Error.ShouldBeOfType<InvalidPercentageError>().Message.ShouldBe("Enter a percentage from -100 to 100, with at most two decimals.");
        }
    }

    [Test]
    public void EveryKindHasOneTypeAndEveryTypeOfTheUnionHasAKind()
    {
        Type[] variables = [.. typeof(IGlobalVariable).Assembly.GetTypes().Where(type => type.IsClass && type.IsAssignableTo(typeof(IGlobalVariable)))];
        Type[] inTheUnion = [.. typeof(GlobalVariable).GetConstructors().Select(constructor => constructor.GetParameters()).Where(p => p.Length == 1).Select(p => p[0].ParameterType)];

        variables.Select(KindOf).ShouldBe(Enum.GetValues<GlobalVariableKind>(), ignoreOrder: true);
        inTheUnion.ShouldBe(variables, ignoreOrder: true);
    }

    [Test]
    public void AValueKeepsItsTypeItsKindAndItsDate()
    {
        DateOnly june = new(2027, 6, 1);

        GlobalVariableValue interest = GlobalVariableValue.Create(InterestRate.Create(10.25m).Value, june);
        GlobalVariableValue inflation = GlobalVariableValue.Create(InflationRate.Create(-0.5m).Value, june);

        ItShouldBe(interest, GlobalVariableKind.InterestRate, InterestRate.Create(10.25m).Value);
        ItShouldBe(inflation, GlobalVariableKind.InflationRate, InflationRate.Create(-0.5m).Value);

        void ItShouldBe(GlobalVariableValue saved, GlobalVariableKind kind, IGlobalVariable value)
        {
            saved.Kind.ShouldBe(kind);
            saved.CountsFrom.ShouldBe(june);
            saved.Value.Kind.ShouldBe(kind);
            saved.Value.Value.ShouldBe(value);
        }
    }

    [Test]
    public void ACorrectionChangesTheValueAndTheDateButNeverTheKind()
    {
        GlobalVariableValue saved = GlobalVariableValue.Create(InterestRate.Create(10.5m).Value, new DateOnly(2027, 1, 1));

        saved.Correct(InterestRate.Create(10.25m).Value, new DateOnly(2027, 2, 1));

        saved.Value.Value.ShouldBe(InterestRate.Create(10.25m).Value);
        saved.CountsFrom.ShouldBe(new DateOnly(2027, 2, 1));
        Should.Throw<ArgumentException>(() => saved.Correct(InflationRate.Create(4m).Value, new DateOnly(2027, 2, 1)));
        saved.Kind.ShouldBe(GlobalVariableKind.InterestRate);
    }

    private static GlobalVariableKind KindOf(Type variable) =>
        (GlobalVariableKind)variable.GetProperty(nameof(IGlobalVariable.Kind))!.GetValue(null)!;
}
