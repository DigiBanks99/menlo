using Menlo.Application.Insights;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Budget;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Menlo.Lib.Insights.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Menlo.Application.Tests.Insights;

[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class KeptTextsTests(PersistenceFixture fixture)
{
    private static readonly DateTimeOffset At = new(2028, 10, 10, 0, 14, 0, TimeSpan.Zero);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ATextIsReadBackAsItWasKeptAndANewOneTakesItsPlace()
    {
        string hash = Hash();
        await WithAsync((texts, _) => texts.KeepAsync(hash, [Written("First") with { UsedFacts = ["F1", "F2"] }], At, Cancellation));

        WrittenText first = (await FindAsync(hash)).ShouldNotBeNull().ShouldHaveSingleItem();
        await WithAsync((texts, _) => texts.KeepAsync(hash, [Written("Second"), Written("Third")], At, Cancellation));

        first.ShouldSatisfyAllConditions(
            text => text.Title.ShouldBe("First"),
            text => text.PossibleCauses.ShouldBe(["A guess"]),
            text => text.Options.ShouldBe(["Waiting"]),
            text => text.UsedFacts.ShouldBe(["F1", "F2"]));
        (await FindAsync(hash)).ShouldNotBeNull().Select(text => text.Title).ShouldBe(["Second", "Third"]);
        (await FindAsync(Hash())).ShouldBeNull();
    }

    [Test]
    public async Task NothingNoticedIsKeptToo()
    {
        string hash = Hash();

        await WithAsync((texts, _) => texts.KeepAsync(hash, [], At, Cancellation));

        (await FindAsync(hash)).ShouldNotBeNull().ShouldBeEmpty();
    }

    [Test]
    public async Task ATextThatNoStoryUsedForLongIsRemoved()
    {
        (string used, string old, string recent) = (Hash(), Hash(), Hash());
        int year = fixture.TakeYears();
        YearVerdict verdict = new(year, false, [1], 1m, 1m, VarianceBand.Better, [], null);
        Story story = new("key", StoryTab.WorthThinkingAbout, 1m, [], new StoryText("Title", "Sentence.", [], null, [])) { TextHash = used };
        await WithAsync(async (texts, context) =>
        {
            context.YearInsights.Add(YearInsights.Of(new YearResult(verdict, [story], null), "fingerprint", At));
            await texts.KeepAsync(used, [Written("Used")], At, Cancellation);
            await texts.KeepAsync(old, [Written("Old")], At, Cancellation);
            await texts.KeepAsync(recent, [Written("Recent")], At.AddSeconds(1), Cancellation);
        });

        await WithAsync((texts, _) => texts.CleanUpAsync(At + KeptText.KeptUnused, Cancellation));
        (await FindAsync(old)).ShouldNotBeNull("90 days is not more than 90 days");

        DateTimeOffset later = At.AddSeconds(1) + KeptText.KeptUnused;
        await WithAsync((texts, _) => texts.CleanUpAsync(later, Cancellation));

        (await FindAsync(old)).ShouldBeNull();
        (await FindAsync(recent)).ShouldNotBeNull();
        (await FindAsync(used)).ShouldNotBeNull();
        await WithAsync(async (_, context) => (await context.KeptTexts.SingleAsync(text => text.Id == used, Cancellation)).LastUsedAt.ShouldBe(later));
    }

    private static string Hash() => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray()));

    private static WrittenText Written(string title) => new(title, "Sentence.", "Meaning.", ["A guess"], ["Waiting"]);

    private async Task<IReadOnlyList<WrittenText>?> FindAsync(string hash)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<KeptTexts>().FindAsync(hash, Cancellation);
    }

    private async Task WithAsync(Func<KeptTexts, IInsightsContext, Task> act)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        await act(scope.ServiceProvider.GetRequiredService<KeptTexts>(), scope.ServiceProvider.GetRequiredService<IInsightsContext>());
    }
}
