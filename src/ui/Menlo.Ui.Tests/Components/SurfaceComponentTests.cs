namespace Menlo.Ui.Tests.Components;

public sealed class SurfaceComponentTests
{
    [Test]
    public async Task GivenOnlyABody_WhenTheCardIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlCard>(new Dictionary<string, object?>
        {
            ["ChildContent"] = Rendered.Text("Body")
        });

        ItShouldHaveNoHeaderOrFooter();

        void ItShouldHaveNoHeaderOrFooter()
        {
            document.Find(".mnl-card__body").TextContent.ShouldBe("Body");
            document.QuerySelector(".mnl-card__header").ShouldBeNull();
            document.QuerySelector(".mnl-card__footer").ShouldBeNull();
        }
    }

    [Test]
    public async Task GivenAHeaderAndFooter_WhenAnInteractiveCardIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlCard>(new Dictionary<string, object?>
        {
            ["Header"] = Rendered.Text("Title"),
            ["Footer"] = Rendered.Text("Actions"),
            ["Interactive"] = true,
            ["Padding"] = MnlSize.Lg
        });

        ItShouldRenderAllThreeSections();
        ItShouldSayItIsInteractiveAndLarge();

        void ItShouldRenderAllThreeSections()
        {
            document.Find("header.mnl-card__header").TextContent.ShouldBe("Title");
            document.Find("footer.mnl-card__footer").TextContent.ShouldBe("Actions");
        }

        void ItShouldSayItIsInteractiveAndLarge()
        {
            IElement card = document.Find("article.mnl-card");
            card.GetAttribute("data-interactive").ShouldBe("true");
            card.GetAttribute("data-padding").ShouldBe("lg");
        }
    }

    [Test]
    public async Task GivenAnId_WhenThePanelIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlPanel>(new Dictionary<string, object?>
        {
            ["id"] = "category-panel",
            ["Mode"] = MnlPanelMode.Dialog,
            ["Header"] = Rendered.Text("Add category"),
            ["ChildContent"] = Rendered.Text("The form")
        });

        IElement dialog = document.Find("dialog.mnl-panel");

        ItShouldBeADialogThatMenloJsOpens();
        ItShouldBeNamedByItsTitle();
        ItShouldHaveACloseButton();

        void ItShouldBeADialogThatMenloJsOpens()
        {
            dialog.HasAttribute("data-mnl-panel").ShouldBeTrue();
            dialog.GetAttribute("data-mode").ShouldBe("dialog");
        }

        void ItShouldBeNamedByItsTitle()
        {
            dialog.GetAttribute("aria-labelledby").ShouldBe("category-panel-title");
            document.Find("#category-panel-title").TextContent.ShouldBe("Add category");
        }

        void ItShouldHaveACloseButton()
        {
            IElement close = document.Find("button[data-mnl-close]");
            close.GetAttribute("aria-label").ShouldBe("Close panel");
        }
    }

    [Test]
    [Arguments(-20, "0")]
    [Arguments(62.5, "62.5")]
    [Arguments(140, "100")]
    public async Task GivenAValue_WhenTheProgressBarIsRendered_ThenItIsClampedToAPercentage(double value, string expected)
    {
        IDocument document = await Rendered.ComponentAsync<MnlProgress>(new Dictionary<string, object?>
        {
            ["Value"] = (decimal)value,
            ["Tone"] = MnlTone.Warning,
            ["AriaLabel"] = "Budget 2026 spending this month"
        });

        IElement bar = document.Find("progress");

        bar.GetAttribute("value").ShouldBe(expected);
        bar.GetAttribute("max").ShouldBe("100");
        bar.GetAttribute("aria-label").ShouldBe("Budget 2026 spending this month");
        document.Find(".mnl-progress").GetAttribute("data-tone").ShouldBe("warning");
    }

    [Test]
    public async Task GivenATrend_WhenTheStatIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlStat>(new Dictionary<string, object?>
        {
            ["Label"] = "Total budget",
            ["Value"] = "R 12 000",
            ["Trend"] = "+4.8% vs last month",
            ["TrendDirection"] = MnlTrendDirection.Up,
            ["TrendTone"] = MnlTone.Success
        });

        ItShouldShowTheFigureAndItsLabel();
        ItShouldShowTheTrendAsABadge();

        void ItShouldShowTheFigureAndItsLabel()
        {
            document.Find(".mnl-stat__label").TextContent.ShouldBe("Total budget");
            document.Find(".mnl-stat__value").TextContent.ShouldBe("R 12 000");
        }

        void ItShouldShowTheTrendAsABadge()
        {
            IElement badge = document.Find(".mnl-badge");
            badge.GetAttribute("data-tone").ShouldBe("success");
            badge.GetAttribute("data-direction").ShouldBe("up");
            badge.TextContent.ShouldContain("+4.8% vs last month");
        }
    }

    [Test]
    [Arguments("Sam Example", "SE")]
    [Arguments("alex", "A")]
    [Arguments("  ", "?")]
    public async Task GivenAName_WhenTheAvatarIsRendered_ThenItShowsTheInitials(string name, string initials)
    {
        IDocument document = await Rendered.ComponentAsync<MnlAvatar>(new Dictionary<string, object?> { ["Name"] = name });

        IElement avatar = document.Find(".mnl-avatar");

        avatar.TextContent.Trim().ShouldBe(initials);
        avatar.GetAttribute("aria-label").ShouldBe(name);
    }

    [Test]
    public async Task GivenAnErrorAlert_WhenRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlAlert>(new Dictionary<string, object?>
        {
            ["Title"] = "We couldn't load your budgets.",
            ["ChildContent"] = Rendered.Text("Try again.")
        });

        ItShouldInterruptScreenReaders();

        void ItShouldInterruptScreenReaders()
        {
            IElement alert = document.Find(".mnl-alert");
            alert.GetAttribute("role").ShouldBe("alert");
            alert.GetAttribute("data-tone").ShouldBe("error");
            alert.TextContent.ShouldContain("We couldn't load your budgets.");
        }
    }

    [Test]
    public async Task GivenChildren_WhenTheDisclosureIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlDisclosure>(new Dictionary<string, object?>
        {
            ["Open"] = true,
            ["Summary"] = Rendered.Text("Housing"),
            ["ChildContent"] = Rendered.Text("Rent")
        });

        ItShouldBeAnOpenNativeDisclosure();

        void ItShouldBeAnOpenNativeDisclosure()
        {
            IElement details = document.Find("details.mnl-disclosure");
            details.HasAttribute("open").ShouldBeTrue();
            details.Find("summary").TextContent.ShouldContain("Housing");
            details.Find(".mnl-disclosure__content").TextContent.ShouldBe("Rent");
        }
    }

    [Test]
    public async Task GivenNoChildren_WhenTheDisclosureIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlDisclosure>(new Dictionary<string, object?>
        {
            ["Summary"] = Rendered.Text("Rent")
        });

        ItShouldBeAPlainRowThatCannotExpand();

        void ItShouldBeAPlainRowThatCannotExpand()
        {
            document.QuerySelector("details").ShouldBeNull();
            document.Find(".mnl-disclosure__summary").GetAttribute("data-static").ShouldBe("true");
        }
    }

    [Test]
    public async Task GivenTwoPhotos_WhenTheyAreRendered_ThenEachHasAThumbnailAndAFullScreenViewItLinksTo()
    {
        IDocument document = await Rendered.ComponentAsync<MnlPhotos>(new Dictionary<string, object?>
        {
            ["Id"] = "slip",
            ["Photos"] = (IReadOnlyList<MnlPhoto>)[new("/a.jpg", "Photo 1"), new("/b.jpg", "Photo 2")]
        });

        ItShouldLinkEachThumbnailToItsFullScreenView();
        ItShouldGiveEachFullScreenViewACloseLinkBackToThePhotos();

        void ItShouldLinkEachThumbnailToItsFullScreenView()
        {
            document.QuerySelectorAll(".mnl-photos__thumb").Select(link => link.GetAttribute("href")).ShouldBe(["#slip-1", "#slip-2"]);
            document.QuerySelectorAll(".mnl-photos__full").Select(view => view.Id).ShouldBe(["slip-1", "slip-2"]);
            document.QuerySelectorAll(".mnl-photos__thumb img").Select(img => img.GetAttribute("alt")).ShouldBe(["Photo 1", "Photo 2"]);
        }

        void ItShouldGiveEachFullScreenViewACloseLinkBackToThePhotos() =>
            document.QuerySelectorAll(".mnl-photos__close").Select(link => link.GetAttribute("href")).ShouldBe(["#slip", "#slip"]);
    }

    [Test]
    [Arguments(1, "H1", "display")]
    [Arguments(3, "H3", "xl")]
    [Arguments(9, "H4", "md")]
    public async Task GivenALevel_WhenTheHeadingIsRendered_ThenTheElementAndDefaultSizeFollowIt(int level, string tag, string size)
    {
        IDocument document = await Rendered.ComponentAsync<MnlHeading>(new Dictionary<string, object?>
        {
            ["Level"] = level,
            ["ChildContent"] = Rendered.Text("Title")
        });

        IElement heading = document.Find(".mnl-heading");

        heading.TagName.ShouldBe(tag);
        heading.GetAttribute("data-size").ShouldBe(size);
    }

    [Test]
    public async Task GivenATriggerAndContent_WhenTheMenuIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlMenu>(new Dictionary<string, object?>
        {
            ["Id"] = "account-menu",
            ["Label"] = "Account menu for Sam Example",
            ["Trigger"] = Rendered.Text("SE"),
            ["ChildContent"] = Rendered.Text("Sign out"),
            ["data-testid"] = "menu"
        });

        ItShouldOpenThePanelFromAButtonTheKeyboardCanReach();
        ItShouldNameTheTriggerAndThePanel();
        ItShouldHoldTheContentInAClosedPopover();
        ItShouldNeedNoScriptOrInlineStyle();

        void ItShouldOpenThePanelFromAButtonTheKeyboardCanReach()
        {
            IElement trigger = document.Find("button.mnl-menu__trigger");
            trigger.GetAttribute("type").ShouldBe("button");
            trigger.GetAttribute("popovertarget").ShouldBe("account-menu");
            trigger.GetAttribute("aria-controls").ShouldBe("account-menu");
            trigger.TextContent.ShouldBe("SE");
        }

        void ItShouldNameTheTriggerAndThePanel()
        {
            document.Find("button.mnl-menu__trigger").GetAttribute("aria-label").ShouldBe("Account menu for Sam Example");
            document.Find("#account-menu").GetAttribute("aria-label").ShouldBe("Account menu for Sam Example");
        }

        void ItShouldHoldTheContentInAClosedPopover()
        {
            IElement panel = document.Find("#account-menu");
            panel.GetAttribute("popover").ShouldBe("auto");
            panel.TextContent.ShouldBe("Sign out");
            document.Find(".mnl-menu").GetAttribute("data-testid").ShouldBe("menu");
        }

        void ItShouldNeedNoScriptOrInlineStyle()
        {
            document.QuerySelectorAll("[style], script").ShouldBeEmpty();
            document.All.SelectMany(element => element.Attributes)
                .Where(attribute => attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase) || attribute.Name.StartsWith("hx-on", StringComparison.OrdinalIgnoreCase))
                .ShouldBeEmpty();
        }
    }

    [Test]
    public async Task GivenAPicker_WhenItIsRendered()
    {
        string[] items = ["Household", "Member A", "Member B"];
        IDocument document = await Rendered.ComponentAsync<MnlPicker<string>>(new Dictionary<string, object?>
        {
            ["Id"] = "whose-month",
            ["Label"] = "Whose month",
            ["Items"] = items,
            ["Selected"] = "Member A",
            ["Href"] = (Func<string, string>)(item => $"/?view={Array.IndexOf(items, item)}"),
            ["ValueTemplate"] = (RenderFragment<string>)(item => Rendered.Text($"[{item}]")),
            ["ItemTemplate"] = (RenderFragment<string>)(item => Rendered.Text($"{item}, on plan")),
            ["ItemAttributes"] = (Func<string, IReadOnlyDictionary<string, object>>)(item => new Dictionary<string, object>
            {
                ["hx-get"] = $"/month/{Array.IndexOf(items, item)}",
                ["data-testid"] = "choice"
            }),
            ["ButtonAttributes"] = new Dictionary<string, object> { ["data-testid"] = "choose" },
            ["data-testid"] = "picker"
        });

        IElement button = document.Find("button");
        IElement menu = document.Find("#whose-month");
        IElement[] links = [.. menu.QuerySelectorAll("li > a")];

        ItShouldShowTheChosenItemOnTheButtonAndEveryItemInTheMenu();
        ItShouldMarkOnlyTheChosenItem();
        ItShouldLinkEachItemToItsAddress();
        ItShouldPassExtraAttributesOn();
        ItShouldNameTheButtonAndTheMenu();

        void ItShouldShowTheChosenItemOnTheButtonAndEveryItemInTheMenu()
        {
            button.TextContent.ShouldContain("[Member A]");
            links.Select(link => link.TextContent).ShouldBe(["Household, on plan", "Member A, on plan", "Member B, on plan"]);
        }

        void ItShouldMarkOnlyTheChosenItem() =>
            links.Select(link => link.GetAttribute("aria-current")).ShouldBe([null, "true", null]);

        void ItShouldLinkEachItemToItsAddress() =>
            links.Select(link => link.GetAttribute("href")).ShouldBe(["/?view=0", "/?view=1", "/?view=2"]);

        void ItShouldPassExtraAttributesOn()
        {
            links.Select(link => link.GetAttribute("hx-get")).ShouldBe(["/month/0", "/month/1", "/month/2"]);
            links.ShouldAllBe(link => link.GetAttribute("data-testid") == "choice");
            button.GetAttribute("data-testid").ShouldBe("choose");
            document.Find(".mnl-picker").GetAttribute("data-testid").ShouldBe("picker");
        }

        // The button's name is its text, so that it holds the choice too: an aria-label would hide it
        void ItShouldNameTheButtonAndTheMenu()
        {
            button.HasAttribute("aria-label").ShouldBeFalse();
            button.TextContent.Trim().ShouldStartWith("Whose month:");
            menu.GetAttribute("aria-label").ShouldBe("Whose month");
        }
    }

    [Test]
    public async Task GivenATone_WhenTheDotIsRendered_ThenItIsDecoration()
    {
        IDocument document = await Rendered.ComponentAsync<MnlDot>(new Dictionary<string, object?> { ["Tone"] = MnlTone.Error });

        IElement dot = document.Find(".mnl-dot");

        dot.GetAttribute("data-tone").ShouldBe("error");
        dot.GetAttribute("aria-hidden").ShouldBe("true");
    }

    [Test]
    [Arguments(MnlTone.Success, "success")]
    [Arguments(MnlTone.Info, "info")]
    [Arguments(MnlTone.Warning, "warning")]
    [Arguments(MnlTone.Error, "error")]
    [Arguments(MnlTone.Neutral, null)]
    public async Task GivenATone_WhenTheBannerAndTheStatAreRendered_ThenTheyCarryItAndNeutralAddsNothing(MnlTone tone, string? expected)
    {
        IDocument header = await Rendered.ComponentAsync<MnlPageHeader>(new Dictionary<string, object?>
        {
            ["Tone"] = tone,
            ["Hero"] = Rendered.Text("Title")
        });
        IDocument stat = await Rendered.ComponentAsync<MnlStat>(new Dictionary<string, object?>
        {
            ["Tone"] = tone,
            ["Label"] = "Expected Net",
            ["Value"] = "R 4 300"
        });

        header.Find(".mnl-page-header__banner").GetAttribute("data-tone").ShouldBe(expected);
        stat.Find(".mnl-stat").GetAttribute("data-tone").ShouldBe(expected);
    }

    [Test]
    public async Task GivenFigures_WhenTheFigureListIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlFigureList>(new Dictionary<string, object?>
        {
            ["Title"] = "R 700 less than planned",
            ["Tone"] = MnlTone.Warning,
            ["Figures"] = (IReadOnlyList<MnlFigure>)[new("Fuel", "−R 900"), new("Water", "R 200", MnlTone.Neutral)]
        });

        IElement[] rows = [.. document.QuerySelectorAll("ul[role='list'] > li")];

        ItShouldShowEachNameWithItsAmount();
        ItShouldNameTheList();
        ItShouldColourTheAmountsAloneAndLetARowDiffer();

        void ItShouldShowEachNameWithItsAmount() =>
            rows.Select(row => (row.Find(".mnl-figure-list__name").TextContent, row.Find(".mnl-figure-list__amount").TextContent))
                .ShouldBe([("Fuel", "−R 900"), ("Water", "R 200")]);

        void ItShouldNameTheList()
        {
            document.Find("ul").GetAttribute("aria-label").ShouldBe("R 700 less than planned");
            document.Find(".mnl-figure-list__title").TextContent.ShouldBe("R 700 less than planned");
        }

        void ItShouldColourTheAmountsAloneAndLetARowDiffer()
        {
            rows.Select(row => row.Find(".mnl-figure-list__amount").GetAttribute("data-tone")).ShouldBe(["warning", null]);
            document.QuerySelectorAll("[data-tone]").Length.ShouldBe(1);
        }
    }

    [Test]
    public async Task GivenATone_WhenTheHeadingIsRendered_ThenItCarriesItAndNoToneAddsNothing()
    {
        IDocument toned = await Rendered.ComponentAsync<MnlHeading>(new Dictionary<string, object?> { ["Tone"] = MnlTextTone.Error });
        IDocument plain = await Rendered.ComponentAsync<MnlHeading>();

        toned.Find(".mnl-heading").GetAttribute("data-tone").ShouldBe("error");
        plain.Find(".mnl-heading").HasAttribute("data-tone").ShouldBeFalse();
    }

    [Test]
    public async Task GivenNoFigures_WhenTheFigureListIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlFigureList>(new Dictionary<string, object?>
        {
            ["Title"] = "As planned",
            ["Figures"] = Array.Empty<MnlFigure>()
        });

        ItShouldShowOnlyTheTitle();

        void ItShouldShowOnlyTheTitle()
        {
            document.Find(".mnl-figure-list__title").TextContent.ShouldBe("As planned");
            document.QuerySelector("ul").ShouldBeNull();
        }
    }
}
