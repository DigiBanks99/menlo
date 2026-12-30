namespace Menlo.Ui.Tests.Components;

public sealed class StoryPanelTests
{
    private const string Tabs = "[data-testid=mnl-story-panel-tabs] a";
    private const string Empty = "[data-testid=mnl-story-panel-empty]";
    private const string Open = "[data-testid=mnl-story-panel-open]";
    private const string Next = "[data-testid=mnl-story-panel-next]";
    private const string Switch = "[data-testid=mnl-story-panel-switch]";
    private const string Queue = "[data-testid=mnl-story-panel-queue]";
    private const string Marks = "[data-testid=mnl-story-panel-marks]";
    private const string Title = "[data-testid=mnl-story-panel-title]";
    private const string AwayRow = "[data-testid=mnl-story-panel-away-row]";
    private const string Row = "[data-testid=mnl-story-panel-row]";

    private static readonly MnlStory Bread = new(MnlIconName.TrendingUp, "Bread keeps going up", "It went from R 20 to R 25.")
    {
        Effect = new MnlFigure("so far this year", "R 45"),
        Parts = [new MnlStoryPart("Inflation", "R 1 a month", 25), new MnlStoryPart("The rest", "R 4 a month", 100)],
        Meaning = "Most of it is flour.",
        Others = ["Milk keeps going up. It went from R 15 to R 17.", "Eggs are higher every winter."],
        Options = [new MnlFigure("Baking it", "saves about R 60 a year"), new MnlFigure("Planning for it", string.Empty)],
        Key = "bread",
        Link = new MnlStoryLink("There is more about bread", "/bread")
    };

    private static readonly MnlStory Away = new(MnlIconName.Zap, "Rent went up", "Put away by Sam.") { Key = "rent" };

    [Test]
    public async Task GivenNoStories_WhenTheTabIsOpen()
    {
        IDocument document = await RenderAsync([]);

        ItShouldSayWhy();
        ItShouldStillOfferTheTabs();

        void ItShouldSayWhy()
        {
            document.Find(Empty).TextContent.ShouldContain("Nothing yet");
            document.Find(Empty).TextContent.ShouldContain("It needs more months.");
            document.QuerySelector(Open).ShouldBeNull();
            document.QuerySelector(Switch).ShouldBeNull();
        }

        void ItShouldStillOfferTheTabs() => document.QuerySelectorAll(Tabs).Length.ShouldBe(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task GivenOneStory_WhenTheTabIsOpen(bool showAll)
    {
        IDocument document = await RenderAsync([Bread], showAll: showAll);

        ItShouldTellTheWholeStory();
        ItShouldOfferNoOtherStory();
        ItShouldMarkTheOpenTab();

        void ItShouldTellTheWholeStory()
        {
            IElement open = document.Find(Open);
            open.Find("h3").TextContent.ShouldBe("Bread keeps going up");
            open.TextContent.ShouldContain("It went from R 20 to R 25.");
            document.Find("[data-testid=mnl-story-panel-effect]").TextContent.ShouldContain("R 45");
            document.Find("[data-testid=mnl-story-panel-effect]").TextContent.ShouldContain("so far this year");
            document.QuerySelectorAll("[data-testid=mnl-story-panel-parts] progress").Select(bar => bar.GetAttribute("value")).ShouldBe(["25", "100"]);
            document.Find("[data-testid=mnl-story-panel-parts]").TextContent.ShouldContain("R 4 a month");
            document.Find("[data-testid=mnl-story-panel-meaning]").TextContent.ShouldContain("Most of it is flour.");
            document.QuerySelectorAll("[data-testid=mnl-story-panel-others] li").Select(other => other.TextContent)
                .ShouldBe(["Milk keeps going up. It went from R 15 to R 17.", "Eggs are higher every winter."]);
            document.Find("[data-testid=mnl-story-panel-options]").TextContent.ShouldContain("saves about R 60 a year");
        }

        void ItShouldOfferNoOtherStory()
        {
            document.QuerySelector(Next).ShouldBeNull();
            document.QuerySelector(Switch).ShouldBeNull();
            document.QuerySelector(Queue).ShouldBeNull();
            document.QuerySelector(Marks).ShouldBeNull();
        }

        void ItShouldMarkTheOpenTab()
        {
            document.QuerySelectorAll(Tabs).Select(tab => tab.GetAttribute("aria-current")).ShouldBe(["true", null]);
            document.Find("section").GetAttribute("data-tone").ShouldBe("warning");
            document.Find("h2").TextContent.ShouldBe("Worth a look");
            document.Find("section").GetAttribute("aria-labelledby").ShouldBe(document.Find("h2").Id);
        }
    }

    [Test]
    public async Task GivenAStoryWithOnlyASentence_WhenItIsOpen()
    {
        IDocument document = await RenderAsync([new MnlStory(MnlIconName.CircleCheck, "Milk is on plan", "You paid what you planned.")]);

        ItShouldLeaveOutTheRest();

        void ItShouldLeaveOutTheRest()
        {
            foreach (string part in new[] { "label", "effect", "parts", "meaning", "reasons", "others", "options" })
            {
                document.QuerySelector($"[data-testid=mnl-story-panel-{part}]").ShouldBeNull(part);
            }
        }
    }

    [Test]
    [Arguments(0, "Story 1", "1 of 10", "Next", "/list?story=2")]
    [Arguments(1, "Story 1", "1 of 10", "Next", "/list?story=2")]
    [Arguments(9, "Story 9", "9 of 10", "Next", "/list?story=10")]
    [Arguments(10, "Story 10", "10 of 10", "Start again", "/list?story=1")]
    [Arguments(12, "Story 10", "10 of 10", "Start again", "/list?story=1")]
    public async Task GivenTwelveStories_WhenOneIsShownAtATime(int current, string title, string count, string next, string href)
    {
        IDocument document = await RenderAsync(Twelve(), current);

        ItShouldGoThroughTheFirstTen();
        ItShouldOfferAllOfThem();
        ItShouldGiveEveryLinkItsAttributesAndAnIdOfItsOwn();

        void ItShouldGoThroughTheFirstTen()
        {
            document.Find($"{Open} h3").TextContent.ShouldBe(title);
            document.Find("[data-testid=mnl-story-panel-count]").TextContent.ShouldBe(count);
            document.Find(Next).TextContent.Trim().ShouldBe(next);
            document.Find(Next).GetAttribute("href").ShouldBe(href);
            document.QuerySelectorAll($"{Queue} a").Length.ShouldBe(10);
        }

        void ItShouldOfferAllOfThem()
        {
            document.Find(Switch).TextContent.Trim().ShouldBe("See all 12");
            document.Find(Switch).GetAttribute("href").ShouldBe("/list?all=true");
        }

        void ItShouldGiveEveryLinkItsAttributesAndAnIdOfItsOwn()
        {
            IElement[] links = [.. document.QuerySelectorAll("a")];
            links.ShouldAllBe(link => link.GetAttribute("hx-get") == link.GetAttribute("href"));
            links.Select(link => link.Id).ShouldAllBe(id => !string.IsNullOrEmpty(id));
            links.Select(link => link.Id).ShouldBeUnique();
        }
    }

    [Test]
    public async Task GivenTwelveStories_WhenAllAreShown()
    {
        IDocument document = await RenderAsync([.. Twelve()[..11], Bread], current: 3, showAll: true);

        ItShouldListEveryOne();
        ItShouldOfferTheWayBack();

        void ItShouldListEveryOne()
        {
            document.QuerySelectorAll(Row).Length.ShouldBe(12);
            document.QuerySelectorAll(Row)[11].TextContent.ShouldContain("Eggs are higher every winter.");
            document.Find("[data-testid=mnl-story-panel-all]").TextContent.ShouldBe("All 12");
            document.QuerySelector(Open).ShouldBeNull();
        }

        void ItShouldOfferTheWayBack()
        {
            document.Find(Switch).TextContent.Trim().ShouldBe("One at a time");
            document.Find(Switch).GetAttribute("href").ShouldBe("/list?story=3");
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task GivenEveryStoryWasPutAway_WhenTheTabIsOpen(bool showAll)
    {
        IDocument document = await RenderAsync([], showAll: showAll, putAway: [Away]);

        document.Find(Empty).TextContent.ShouldContain("Nothing yet");
        document.Find(Switch).TextContent.ShouldBe(showAll ? "Hide what was put away" : "See what was put away");
        document.Find(Switch).GetAttribute("href").ShouldBe(showAll ? "/list?story=1" : "/list?all=true");
        document.QuerySelectorAll(AwayRow).Length.ShouldBe(showAll ? 1 : 0);
    }

    [Test]
    public async Task GivenOneStoryAndAnotherThatWasPutAway_WhenEveryOneIsShown()
    {
        IDocument document = await RenderAsync([Bread], showAll: true, putAway: [Away]);

        document.QuerySelectorAll(Row).ShouldHaveSingleItem().TextContent.ShouldContain("Do bread");
        IElement away = document.QuerySelectorAll(AwayRow).ShouldHaveSingleItem();
        away.TextContent.ShouldContain("Rent went up");
        away.TextContent.ShouldContain("Put away by Sam.");
        away.TextContent.ShouldContain("Undo rent");
    }

    [Test]
    public async Task GivenOneStoryAndAnotherThatWasPutAway_WhenItIsOpen()
    {
        IDocument document = await RenderAsync([Bread], putAway: [Away]);

        document.Find(Open).TextContent.ShouldContain("Do bread");
        document.Find(Switch).TextContent.Trim().ShouldBe("See all 2");
        document.QuerySelector(Next).ShouldBeNull();
        document.QuerySelector(AwayRow).ShouldBeNull();
        document.Find("[data-testid=mnl-story-panel-link]").GetAttribute("href").ShouldBe("/bread");
        document.Find(Title).HasAttribute("autofocus").ShouldBeFalse();
    }

    [Test]
    public async Task GivenAButtonWasUsed_WhenThePanelComesBack()
    {
        IDocument document = await RenderAsync([Bread], focusTitle: true);

        document.Find(Title).HasAttribute("autofocus").ShouldBeTrue();
        document.Find(Title).GetAttribute("tabindex").ShouldBe("-1");
    }

    [Test]
    public async Task GivenAStoryWithMoreToRead_WhenItIsOpenOrInTheList()
    {
        MnlStory[] stories = [Bread with { More = new MnlStoryLink("See the figures", "/figures") }, .. Twelve()];

        IElement button = (await RenderAsync(stories)).Find("[data-testid=mnl-story-panel-more]");
        IDocument list = await RenderAsync(stories, showAll: true);

        button.GetAttribute("href").ShouldBe("/figures");
        button.TextContent.Trim().ShouldBe("See the figures");
        list.QuerySelectorAll("[data-testid=mnl-story-panel-row] h3 a").ShouldHaveSingleItem().GetAttribute("href").ShouldBe("/figures");
    }

    [Test]
    public async Task GivenAStoryWithGuessesAndALabel_WhenItIsOpenOrInTheList()
    {
        MnlStory[] stories = [Bread with { PossibleReasons = ["Flour may cost more", "A <b>new</b> baker"], Label = "Found by hand" }];

        IDocument open = await RenderAsync(stories);
        IElement row = (await RenderAsync([.. stories, .. Twelve()], showAll: true)).QuerySelectorAll(Row)[0];

        ItShouldSayThatTheyAreGuesses();
        ItShouldShowTheLabelInBothAndTheGuessesOnlyInTheOpenStory();

        void ItShouldSayThatTheyAreGuesses()
        {
            IElement reasons = open.Find("[data-testid=mnl-story-panel-reasons]");
            reasons.Find("h4").TextContent.ShouldBe("Possible reasons");
            reasons.QuerySelectorAll("li").Select(reason => reason.TextContent).ShouldBe(["Flour may cost more", "A <b>new</b> baker"]);
        }

        void ItShouldShowTheLabelInBothAndTheGuessesOnlyInTheOpenStory()
        {
            open.Find("[data-testid=mnl-story-panel-label]").TextContent.ShouldBe("Found by hand");
            row.Find("[data-testid=mnl-story-panel-label]").TextContent.ShouldBe("Found by hand");
            row.TextContent.ShouldNotContain("Flour may cost more");
        }
    }

    private static MnlStory[] Twelve() =>
        [.. Enumerable.Range(1, 12).Select(number => new MnlStory(MnlIconName.Zap, $"Story {number}", "It went up."))];

    private static async Task<IDocument> RenderAsync(
        MnlStory[] stories, int current = 1, bool showAll = false, MnlStory[]? putAway = null, bool focusTitle = false)
    {
        MnlStoryTab look = new("look", "Worth a look", stories.Length, MnlIconName.Lightbulb, MnlTone.Warning, "/list?tab=look");
        return await Rendered.ComponentAsync<MnlStoryPanel>(new Dictionary<string, object?>
        {
            ["Id"] = "stories",
            ["Label"] = "What stands out",
            ["Tabs"] = new[] { look, new MnlStoryTab("fine", "Fine", 0, MnlIconName.Check, MnlTone.Success, "/list?tab=fine") },
            ["Open"] = look,
            ["Stories"] = stories,
            ["Current"] = current,
            ["ShowAll"] = showAll,
            ["Buttons"] = putAway is null ? null : ButtonOf("Do"),
            ["PutAway"] = putAway ?? [],
            ["PutAwayButtons"] = ButtonOf("Undo"),
            ["FocusTitle"] = focusTitle,
            ["StoryHref"] = (Func<int, string>)(position => $"/list?story={position}"),
            ["AllHref"] = "/list?all=true",
            ["LinkAttributes"] = (Func<string, IReadOnlyDictionary<string, object>>)(url => new Dictionary<string, object> { ["hx-get"] = url }),
            ["EmptyTitle"] = "Nothing yet",
            ["EmptyMessage"] = "It needs more months."
        });

        static RenderFragment<MnlStory> ButtonOf(string text) => story => builder => builder.AddContent(0, $"{text} {story.Key}");
    }
}
