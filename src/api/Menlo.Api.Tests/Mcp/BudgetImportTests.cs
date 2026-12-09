using CSharpFunctionalExtensions;
using Menlo.Api.Mcp;
using Menlo.Lib.Budget.Errors;
using ModelContextProtocol;

namespace Menlo.Api.Tests.Mcp;

public sealed class BudgetImportTests : TestFixture
{
    private static readonly Guid Existing = Guid.NewGuid();

    [Test]
    [Arguments("Groceries", "groceries")]
    [Arguments("  Groceries ", "GROCERIES")]
    [Arguments("Groceries", "Groceries ")]
    public void GivenNamesThatDifferOnlyInCaseOrSpaces_WhenComparing(string left, string right) =>
        BudgetImport.SameName(left, right).ShouldBeTrue();

    [Test]
    public void GivenDifferentNames_WhenComparing() =>
        BudgetImport.SameName("Groceries", "Grocery").ShouldBeFalse();

    [Test]
    public async Task GivenARecordThatExists_WhenAdding()
    {
        bool added = false;

        AddResult result = await BudgetImport.FindOrAddAsync(
            () => Task.FromResult<Guid?>(Existing),
            () =>
            {
                added = true;
                return Task.FromResult(Result.Success<Guid, BudgetError>(Guid.NewGuid()));
            },
            _ => true);

        ItShouldReturnTheExistingOne();
        ItShouldNotHaveAdded();

        void ItShouldReturnTheExistingOne() => result.ShouldBe(new AddResult(Existing, Created: false));

        void ItShouldNotHaveAdded() => added.ShouldBeFalse();
    }

    [Test]
    public async Task GivenNoRecord_WhenAdding()
    {
        Guid id = Guid.NewGuid();

        AddResult result = await BudgetImport.FindOrAddAsync(
            () => Task.FromResult<Guid?>(null),
            () => Task.FromResult(Result.Success<Guid, BudgetError>(id)),
            _ => true);

        result.ShouldBe(new AddResult(id, Created: true));
    }

    [Test]
    public async Task GivenAnAddRefusedAsADuplicateFromARace_WhenAdding()
    {
        int finds = 0;

        AddResult result = await BudgetImport.FindOrAddAsync(
            () => Task.FromResult<Guid?>(++finds == 1 ? null : Existing),
            () => Task.FromResult(Result.Failure<Guid, BudgetError>(new CategoryNameTakenError("Food"))),
            error => error is CategoryNameTakenError);

        ItShouldReadAgainAndReturnTheExistingOne();

        void ItShouldReadAgainAndReturnTheExistingOne() => result.ShouldSatisfyAllConditions(
            r => r.ShouldBe(new AddResult(Existing, Created: false)),
            _ => finds.ShouldBe(2));
    }

    [Test]
    public async Task GivenAnAddRefusedForAnotherReason_WhenAdding()
    {
        McpException? thrown = null;

        try
        {
            await BudgetImport.FindOrAddAsync(
                () => Task.FromResult<Guid?>(null),
                () => Task.FromResult(Result.Failure<Guid, BudgetError>(new InvalidPayersError("they add to 90"))),
                _ => false);
        }
        catch (McpException exception)
        {
            thrown = exception;
        }

        ItShouldCarryTheCodeAndMessage();

        void ItShouldCarryTheCodeAndMessage() => thrown.ShouldNotBeNull().Message.ShouldContain("Budget.");
    }
}
