namespace Menlo.Ui.Tests.Layouts;

public sealed class ShellTests
{
    private static readonly MnlNavItem[] NavItems =
    [
        new("Home", "/", MnlIconName.House),
        new("Budgets", "/budgets", MnlIconName.Wallet)
    ];

    [Test]
    [Arguments("/", "/", true)]
    [Arguments("/", "/budgets", false)]
    [Arguments("/budgets", "/budgets", true)]
    [Arguments("/budgets", "/budgets/123", true)]
    [Arguments("/budgets", "/budgets-archive", false)]
    [Arguments("/budgets", "/", false)]
    public void GivenANavItem_WhenCheckedAgainstAPath_ThenItIsCurrentForItsOwnSection(string href, string path, bool expected)
    {
        MnlNavItem item = new("Item", href, MnlIconName.House);

        item.IsCurrent(path).ShouldBe(expected);
    }

    [Test]
    public async Task GivenABudgetPath_WhenTheAppShellIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlAppShell>(new Dictionary<string, object?>
        {
            ["NavItems"] = NavItems,
            ["CurrentPath"] = "/budgets/123",
            ["UserName"] = "Sam Example",
            ["UserMenu"] = Rendered.Text("Sign out"),
            ["ChildContent"] = Rendered.Text("Page")
        });

        ItShouldMarkOnlyBudgetsAsCurrent();
        ItShouldShowWhoIsSignedIn();
        ItShouldMakeTheAvatarTheTriggerOfTheUserMenu();
        ItShouldRenderThePageInMain();
        ItShouldOfferASkipLinkAsTheFirstFocusableElement();

        void ItShouldMarkOnlyBudgetsAsCurrent()
        {
            document.Find("a[href='/budgets']").GetAttribute("aria-current").ShouldBe("page");
            document.Find(".mnl-app-shell__nav-link[href='/']").HasAttribute("aria-current").ShouldBeFalse();
        }

        void ItShouldShowWhoIsSignedIn() => document.Find(".mnl-avatar").GetAttribute("aria-label").ShouldBe("Sam Example");

        void ItShouldMakeTheAvatarTheTriggerOfTheUserMenu()
        {
            IElement trigger = document.Find("header button.mnl-menu__trigger");
            trigger.GetAttribute("aria-label").ShouldBe("Menu for Sam Example");
            trigger.QuerySelector(".mnl-avatar").ShouldNotBeNull();
            IElement panel = document.Find("#" + trigger.GetAttribute("popovertarget"));
            panel.TextContent.ShouldContain("Signed in as");
            panel.TextContent.ShouldContain("Sam Example");
            panel.TextContent.ShouldContain("Sign out");
        }

        void ItShouldRenderThePageInMain() => document.Find("main").TextContent.Trim().ShouldBe("Page");

        void ItShouldOfferASkipLinkAsTheFirstFocusableElement()
        {
            document.QuerySelectorAll("main").Length.ShouldBe(1);
            IElement skip = document.Find("a, button, [tabindex='0']");
            skip.GetAttribute("data-testid").ShouldBe("mnl-skip-link");
            skip.GetAttribute("href").ShouldBe("#main");
            skip.TextContent.Trim().ShouldBe("Skip to main content");
            document.Find("main").Id.ShouldBe("main");
            document.Find("main").GetAttribute("tabindex").ShouldBe("-1");
        }
    }

    [Test]
    public async Task GivenPinnedItems_WhenTheAppShellIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlAppShell>(new Dictionary<string, object?>
        {
            ["NavItems"] = NavItems,
            ["PinnedNavItems"] = new MnlNavItem[] { new("Settings", "/settings", MnlIconName.Settings) },
            ["CurrentPath"] = "/settings/rates",
            ["UserName"] = "Sam Example",
            ["ChildContent"] = Rendered.Text("Page")
        });

        ItShouldKeepThemApartFromTheOthersInTheNavigation();
        ItShouldHoldEveryItemInThePersonsMenu();

        void ItShouldKeepThemApartFromTheOthersInTheNavigation()
        {
            Labels(".mnl-app-shell__nav-list a").ShouldBe(["Home", "Budgets"]);
            Labels(".mnl-app-shell__nav-pinned a").ShouldBe(["Settings"]);
            document.Find(".mnl-app-shell__nav-pinned a").GetAttribute("aria-current").ShouldBe("page");
        }

        void ItShouldHoldEveryItemInThePersonsMenu()
        {
            Labels(".mnl-menu [popover] .mnl-app-shell__drawer-list a").ShouldBe(["Home", "Budgets"]);
            Labels(".mnl-menu [popover] .mnl-app-shell__drawer-pinned a").ShouldBe(["Settings"]);
            IElement close = document.Find(".mnl-menu__close");
            close.GetAttribute("popovertargetaction").ShouldBe("hide");
            close.GetAttribute("popovertarget").ShouldBe(document.Find(".mnl-menu [popover]").Id);
        }

        string[] Labels(string selector) => [.. document.QuerySelectorAll(selector).Select(link => link.TextContent.Trim())];
    }

    [Test]
    public async Task GivenNoOneIsSignedIn_WhenTheAppShellIsRendered_ThenThereIsNoUserMenu()
    {
        IDocument document = await Rendered.ComponentAsync<MnlAppShell>(new Dictionary<string, object?>
        {
            ["NavItems"] = NavItems,
            ["CurrentPath"] = "/",
            ["UserMenu"] = Rendered.Text("Sign out"),
            ["ChildContent"] = Rendered.Text("Page")
        });

        document.QuerySelector(".mnl-menu").ShouldBeNull();
        document.QuerySelector(".mnl-avatar").ShouldBeNull();
    }

    [Test]
    public async Task GivenANavItemWithABadge_WhenTheAppShellIsRendered()
    {
        MnlNavItem[] items =
        [
            new("Home", "/", MnlIconName.House),
            new("Budgets", "/budgets", MnlIconName.Wallet, Rendered.Text("3"), new Dictionary<string, object> { ["data-live"] = "count" })
        ];

        IDocument document = await Rendered.ComponentAsync<MnlAppShell>(new Dictionary<string, object?>
        {
            ["NavItems"] = items,
            ["CurrentPath"] = "/",
            ["ChildContent"] = Rendered.Text("Page")
        });

        ItShouldShowTheBadgeAfterTheLabelOfThatItemOnly();
        ItShouldPassTheHostsAttributesOntoTheBadge();

        void ItShouldShowTheBadgeAfterTheLabelOfThatItemOnly()
        {
            document.QuerySelectorAll(".mnl-app-shell__badge").ShouldHaveSingleItem().TextContent.ShouldBe("3");
            document.Find("a[href='/budgets'] .mnl-app-shell__badge").ShouldNotBeNull();
        }

        void ItShouldPassTheHostsAttributesOntoTheBadge() =>
            document.Find("[data-testid='mnl-nav-badge-/budgets']").GetAttribute("data-live").ShouldBe("count");
    }

    [Test]
    public async Task GivenANavItemWithAMarker_WhenTheAppShellIsRendered()
    {
        MnlNavItem[] items =
        [
            new("Home", "/", MnlIconName.House),
            new("Budgets", "/budgets", MnlIconName.Wallet, Marker: Rendered.Text("2"))
        ];

        IDocument document = await Rendered.ComponentAsync<MnlAppShell>(new Dictionary<string, object?>
        {
            ["NavItems"] = items,
            ["CurrentPath"] = "/",
            ["ChildContent"] = Rendered.Text("Page")
        });

        document.Find("[data-testid='mnl-nav-marker-/budgets']").TextContent.ShouldBe("2");
        document.Find("a[href='/budgets'] .mnl-app-shell__badge--marker").ShouldNotBeNull();
        document.QuerySelectorAll("[data-testid='mnl-nav-marker-/']").ShouldBeEmpty();
    }

    [Test]
    public async Task GivenAToast_WhenTheDocumentIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlDocument>(new Dictionary<string, object?>
        {
            ["Title"] = "Budgets · Menlo",
            ["StylesBundle"] = "Menlo.Api.styles.css",
            ["Toasts"] = new MnlToastMessage[] { new("Budget 2027 created.", MnlTone.Success) },
            ["ChildContent"] = Rendered.Text("Page")
        });

        ItShouldHaveTheTitle();
        ItShouldLoadEveryScriptAndStylesheetFromThisOrigin();
        ItShouldBoostNavigationWithoutLettingOtherAttributesInherit();
        ItShouldHaveAPanelHost();
        ItShouldShowTheToast();

        void ItShouldHaveTheTitle() => document.Title.ShouldBe("Budgets · Menlo");

        void ItShouldLoadEveryScriptAndStylesheetFromThisOrigin()
        {
            document.QuerySelectorAll("script").ShouldAllBe(script => script.GetAttribute("src")!.StartsWith("/_content/Menlo.Ui/"));
            document.QuerySelectorAll("link[rel='stylesheet']").ShouldAllBe(link => link.GetAttribute("href")!.StartsWith('/'));
            document.QuerySelectorAll("link[rel='stylesheet']").ShouldContain(link => link.GetAttribute("href")!.StartsWith("/Menlo.Api.styles.css?v="));
        }

        void ItShouldBoostNavigationWithoutLettingOtherAttributesInherit()
        {
            document.Body!.GetAttribute("hx-boost").ShouldBe("true");
            document.Body.GetAttribute("hx-inherit").ShouldBe("hx-boost");
            document.Find("meta[name='htmx-config']").GetAttribute("content")!.ShouldContain("\"disableInheritance\":true");
            // New content is wired up as soon as it lands, so a quick click on it isn't lost
            document.Find("meta[name='htmx-config']").GetAttribute("content")!.ShouldContain("\"defaultSettleDelay\":0");
        }

        void ItShouldHaveAPanelHost() => document.Find(MnlPanel.HostSelector).ShouldNotBeNull();

        void ItShouldShowTheToast()
        {
            IElement toast = document.Find("#mnl-toast-region > [data-mnl-toast]");
            toast.GetAttribute("data-tone").ShouldBe("success");
            toast.TextContent.ShouldContain("Budget 2027 created.");
        }
    }
}
