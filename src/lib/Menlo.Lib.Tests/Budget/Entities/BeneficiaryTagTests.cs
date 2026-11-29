using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Budget.Entities;

public sealed class BeneficiaryTagTests
{
    [Test]
    public void ATagIsCreated()
    {
        Result<BeneficiaryTag, BudgetError> result = BeneficiaryTag.Create("  Child A ");

        ItShouldBeCreated();
        ItShouldKeepTheTrimmedName();

        void ItShouldBeCreated() => result.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            r => r.Value.Id.Value.ShouldNotBe(Guid.Empty));

        void ItShouldKeepTheTrimmedName() => result.Value.Name.ShouldBe("Child A");
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public void ATagIsCreatedWithoutAName(string? name)
    {
        Result<BeneficiaryTag, BudgetError> result = BeneficiaryTag.Create(name);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidBeneficiaryTagNameError>()
            .Code.ShouldBe("Budget.InvalidBeneficiaryTagName");
    }

    [Test]
    public void ATagIsCreatedWithANameAtAndOverTheLimit()
    {
        Result<BeneficiaryTag, BudgetError> atTheLimit = BeneficiaryTag.Create(new string('a', BeneficiaryTag.MaxNameLength));
        Result<BeneficiaryTag, BudgetError> overTheLimit = BeneficiaryTag.Create(new string('a', BeneficiaryTag.MaxNameLength + 1));

        ItShouldAllowTheLimit();
        ItShouldRefuseOverTheLimit();

        void ItShouldAllowTheLimit() => atTheLimit.IsSuccess.ShouldBeTrue();

        void ItShouldRefuseOverTheLimit() => overTheLimit.Error.ShouldBeOfType<InvalidBeneficiaryTagNameError>();
    }

    [Test]
    public void ATagIsRenamed()
    {
        BeneficiaryTag tag = BeneficiaryTag.Create("Child A").Value;
        BeneficiaryTagId before = tag.Id;

        UnitResult<BudgetError> result = tag.Rename(" Sam ");

        ItShouldBeRenamed();
        ItShouldKeepItsIdentity();

        void ItShouldBeRenamed() => result.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            _ => tag.Name.ShouldBe("Sam"));

        void ItShouldKeepItsIdentity() => tag.Id.ShouldBe(before);
    }

    [Test]
    [Arguments(null)]
    [Arguments("  ")]
    public void ATagIsRenamedToNothing(string? name)
    {
        BeneficiaryTag tag = BeneficiaryTag.Create("Child A").Value;

        UnitResult<BudgetError> result = tag.Rename(name);

        ItShouldBeRefused();
        ItShouldKeepTheName();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidBeneficiaryTagNameError>();

        void ItShouldKeepTheName() => tag.Name.ShouldBe("Child A");
    }
}
