namespace Menlo.Ui.Tests.Layouts;

public sealed class MnlSettingsLayoutTests
{
    private static readonly MnlSettingsSection[] Sections =
    [
        new("Rates", "/settings/rates"),
        new("People", "/settings/people")
    ];

    [Test]
    [Arguments("/settings/people", true)]
    [Arguments("/settings/people/new", true)]
    [Arguments("/settings/peoples", false)]
    [Arguments("/settings", false)]
    public void ASectionIsOpenAtItsAddressAndUnderIt(string path, bool open) =>
        Sections[1].IsCurrent(path).ShouldBe(open);

    [Test]
    public async Task GivenAnOpenSection_WhenTheSettingsLayoutIsRendered()
    {
        IDocument document = await Rendered.ComponentAsync<MnlSettingsLayout>(new Dictionary<string, object?>
        {
            ["Sections"] = Sections,
            ["CurrentPath"] = "/settings/people",
            ["ChildContent"] = Rendered.Text("The people")
        });

        ItShouldListEverySectionInOrder();
        ItShouldMarkOnlyTheOpenOne();
        ItShouldShowItsContent();

        void ItShouldListEverySectionInOrder()
        {
            document.Find("nav").GetAttribute("aria-label").ShouldBe("Settings sections");
            document.QuerySelectorAll("nav a").Select(link => (link.TextContent, link.GetAttribute("href")))
                .ShouldBe([("Rates", "/settings/rates"), ("People", "/settings/people")]);
        }

        void ItShouldMarkOnlyTheOpenOne()
        {
            document.QuerySelectorAll("[aria-current]").ShouldHaveSingleItem().TextContent.ShouldBe("People");
            document.Find("[aria-current]").GetAttribute("aria-current").ShouldBe("page");
        }

        void ItShouldShowItsContent() => document.Find(".mnl-settings-layout__content").TextContent.Trim().ShouldBe("The people");
    }
}
