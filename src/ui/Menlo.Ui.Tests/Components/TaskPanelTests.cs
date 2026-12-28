namespace Menlo.Ui.Tests.Components;

public sealed class TaskPanelTests
{
    private const string Progress = "[data-testid=mnl-task-panel-marks]";
    private const string Queue = "[data-testid=mnl-task-panel-queue]";
    private const string Next = "[data-testid=mnl-task-panel-next]";
    private const string Switch = "[data-testid=mnl-task-panel-switch]";
    private const string Open = "[data-testid=mnl-task-panel-open]";
    private const string Row = "[data-testid=mnl-task-panel-row]";
    private const string Done = "[data-testid=mnl-task-panel-done]";

    private static readonly MnlTask[] Three =
    [
        new("rates", MnlTone.Error, "Problem", MnlIconName.Receipt, "Pay the rates", "They are late."),
        new("car", MnlTone.Warning, "Do soon", MnlIconName.Calendar, "Book the car in", "It is due in May."),
        new("shelf", MnlTone.Neutral, "When you have time", MnlIconName.Lightbulb, "Fix the shelf", "It leans.")
    ];

    [Test]
    public async Task GivenTasks_WhenOneIsShownAtATime()
    {
        IDocument document = await RenderAsync(Three, current: 2);

        ItShouldNameThePanelByItsTitle();
        ItShouldShowTheOpenTaskOnly();
        ItShouldOfferTheNextTaskAndAllOfThem();
        ItShouldSayWhereItIs();
        ItShouldNotShowTheOtherStates();

        void ItShouldNameThePanelByItsTitle()
        {
            IElement panel = document.Find("section.mnl-task-panel");
            panel.Id.ShouldBe("tasks");
            IElement title = document.Find("h2");
            title.TextContent.ShouldBe("To do");
            panel.GetAttribute("aria-labelledby").ShouldBe(title.Id);
        }

        void ItShouldShowTheOpenTaskOnly()
        {
            IElement open = document.Find(Open);
            open.GetAttribute("data-tone").ShouldBe("warning");
            open.Find("h3").TextContent.ShouldBe("Book the car in");
            open.TextContent.ShouldContain("Do soon");
            open.TextContent.ShouldContain("It is due in May.");
            open.TextContent.ShouldContain("[buttons of car]");
            open.TextContent.ShouldNotContain("[buttons of rates]");
        }

        void ItShouldOfferTheNextTaskAndAllOfThem()
        {
            IElement next = document.Find(Next);
            next.TextContent.Trim().ShouldBe("Skip");
            next.GetAttribute("href").ShouldBe("/list?task=3");
            IElement all = document.Find(Switch);
            all.TextContent.Trim().ShouldBe("See all");
            all.GetAttribute("href").ShouldBe("/list?all=true");
        }

        void ItShouldSayWhereItIs() =>
            document.Find("[data-testid=mnl-task-panel-count]").TextContent.ShouldBe("2 of 3");

        void ItShouldNotShowTheOtherStates()
        {
            document.QuerySelector(Row).ShouldBeNull();
            document.QuerySelector(Done).ShouldBeNull();
        }
    }

    [Test]
    [Arguments(Progress)]
    [Arguments(Queue)]
    public async Task GivenTasks_WhenTheMarksAndTheListAreRendered(string selector)
    {
        IDocument document = await RenderAsync(Three, current: 2);

        IElement[] links = [.. document.Find(selector).QuerySelectorAll("a")];

        ItShouldNameEachTaskAndLinkToIt();
        ItShouldMarkTheOpenOne();
        ItShouldGiveEachLinkItsOwnId();

        void ItShouldNameEachTaskAndLinkToIt()
        {
            string[] names = [.. links.Select(link => link.GetAttribute("aria-label") ?? link.TextContent.Trim())];
            names.ShouldBe(selector == Progress
                ? ["1: Pay the rates", "2: Book the car in", "3: Fix the shelf"]
                : ["Pay the rates", "Book the car in", "Fix the shelf"]);
            links.Select(link => link.GetAttribute("href")).ShouldBe(["/list?task=1", "/list?task=2", "/list?task=3"]);
            document.Find(selector).GetAttribute("aria-label").ShouldNotBeNullOrEmpty();
        }

        void ItShouldMarkTheOpenOne() =>
            links.Select(link => link.GetAttribute("aria-current")).ShouldBe([null, "true", null]);

        void ItShouldGiveEachLinkItsOwnId() =>
            document.QuerySelectorAll("[id]").Select(element => element.Id).ShouldBeUnique();
    }

    [Test]
    [Arguments(0, "Pay the rates")]
    [Arguments(-4, "Pay the rates")]
    [Arguments(3, "Fix the shelf")]
    [Arguments(9, "Fix the shelf")]
    public async Task GivenAPosition_WhenItIsAtOrPastAnEnd(int current, string expected)
    {
        IDocument document = await RenderAsync(Three, current);

        ItShouldOpenTheFirstOrTheLastTask();

        void ItShouldOpenTheFirstOrTheLastTask() => document.Find($"{Open} h3").TextContent.ShouldBe(expected);
    }

    [Test]
    public async Task GivenTheLastTask_WhenItIsOpen()
    {
        IDocument document = await RenderAsync(Three, current: 3);

        ItShouldStartAgainInsteadOfSkip();

        void ItShouldStartAgainInsteadOfSkip()
        {
            IElement next = document.Find(Next);
            next.TextContent.Trim().ShouldBe("Start again");
            next.GetAttribute("href").ShouldBe("/list?task=1");
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task GivenOneTask_WhenThePanelIsRendered(bool showAll)
    {
        IDocument document = await RenderAsync([Three[0]], showAll: showAll);

        ItShouldShowTheTaskOnItsOwn();

        void ItShouldShowTheTaskOnItsOwn()
        {
            document.Find($"{Open} h3").TextContent.ShouldBe("Pay the rates");
            document.Find(Open).TextContent.ShouldContain("[buttons of rates]");
            foreach (string other in new[] { Progress, "[data-testid=mnl-task-panel-count]", Queue, Next, Switch, Row, Done })
            {
                document.QuerySelector(other).ShouldBeNull(other);
            }
        }
    }

    [Test]
    public async Task GivenTasks_WhenAllAreShown()
    {
        IDocument document = await RenderAsync(Three, current: 2, showAll: true);

        ItShouldShowEachTaskWithItsOwnButtons();
        ItShouldOfferOneAtATimeAtTheSamePosition();
        ItShouldNotShowTheOtherStates();

        void ItShouldShowEachTaskWithItsOwnButtons()
        {
            IElement[] rows = [.. document.QuerySelectorAll(Row)];
            rows.Length.ShouldBe(3);
            foreach ((IElement row, MnlTask task) in rows.Zip(Three))
            {
                row.Find("h3").TextContent.ShouldBe(task.Title);
                row.TextContent.ShouldContain(task.Level);
                row.TextContent.ShouldContain(task.Text);
                row.TextContent.ShouldContain($"[buttons of {task.Id}]");
            }

            rows.Select(row => row.GetAttribute("data-tone")).ShouldBe(["error", "warning", null]);
        }

        void ItShouldOfferOneAtATimeAtTheSamePosition()
        {
            IElement one = document.Find(Switch);
            one.TextContent.Trim().ShouldBe("One at a time");
            one.GetAttribute("href").ShouldBe("/list?task=2");
        }

        void ItShouldNotShowTheOtherStates()
        {
            foreach (string other in new[] { Open, Progress, Queue, Next, Done })
            {
                document.QuerySelector(other).ShouldBeNull(other);
            }
        }
    }

    [Test]
    public async Task GivenNoTasks_WhenThePanelIsRendered()
    {
        IDocument document = await RenderAsync([], showAll: true);

        ItShouldSayThereIsNothingToDo();

        void ItShouldSayThereIsNothingToDo()
        {
            document.Find("h2").TextContent.ShouldBe("To do");
            document.Find(Done).TextContent.Trim().ShouldBe("You're up to date.");
            document.Find($"{Done} svg").ShouldNotBeNull();
            document.QuerySelectorAll("a, button, h3").ShouldBeEmpty();
        }
    }

    [Test]
    [Arguments(false, 8)]
    [Arguments(true, 1)]
    public async Task GivenLinkAttributes_WhenThePanelIsRendered(bool showAll, int expected)
    {
        IDocument document = await RenderAsync(Three, showAll: showAll);

        ItShouldPutThemOnEveryLinkWithItsAddress();

        void ItShouldPutThemOnEveryLinkWithItsAddress()
        {
            IElement[] links = [.. document.QuerySelectorAll("a")];
            links.Length.ShouldBe(expected);
            links.ShouldAllBe(link => link.GetAttribute("hx-get") == link.GetAttribute("href"));
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task GivenATaskWasDone_WhenThePageAsksForFocus(bool focus)
    {
        IDocument document = await RenderAsync(Three, focus: focus);

        ItShouldPutFocusOnTheTitleOnlyThen();

        void ItShouldPutFocusOnTheTitleOnlyThen()
        {
            document.Find("h2").GetAttribute("tabindex").ShouldBe("-1");
            document.Find("h2").HasAttribute("autofocus").ShouldBe(focus);
            document.QuerySelectorAll("[autofocus]").Length.ShouldBe(focus ? 1 : 0);
        }
    }

    [Test]
    public async Task GivenATone_WhenTheIconChipIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlIconChip>(new Dictionary<string, object?>
        {
            ["Icon"] = MnlIconName.Calendar,
            ["Tone"] = MnlTone.Warning
        });

        ItShouldTakeTheToneAndHideTheIcon();

        void ItShouldTakeTheToneAndHideTheIcon()
        {
            document.Find(".mnl-icon-chip").GetAttribute("data-tone").ShouldBe("warning");
            document.Find(".mnl-icon-chip svg").GetAttribute("aria-hidden").ShouldBe("true");
        }
    }

    private static async Task<IDocument> RenderAsync(MnlTask[] tasks, int current = 1, bool showAll = false, bool focus = false) =>
        await Rendered.ComponentAsync<MnlTaskPanel>(new Dictionary<string, object?>
        {
            ["Id"] = "tasks",
            ["Title"] = "To do",
            ["Tasks"] = tasks,
            ["Current"] = current,
            ["ShowAll"] = showAll,
            ["FocusTitle"] = focus,
            ["TaskHref"] = (Func<int, string>)(position => $"/list?task={position}"),
            ["AllHref"] = "/list?all=true",
            ["LinkAttributes"] = (Func<string, IReadOnlyDictionary<string, object>>)(url => new Dictionary<string, object> { ["hx-get"] = url }),
            ["Buttons"] = (RenderFragment<MnlTask>)(task => Rendered.Text($"[buttons of {task.Id}]"))
        });
}
