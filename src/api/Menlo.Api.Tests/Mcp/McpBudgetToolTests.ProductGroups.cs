using Menlo.Api.Tests.Fixtures;
using System.Text.Json;

namespace Menlo.Api.Tests.Mcp;

/// <summary>
/// The tool that adds product groups.
/// </summary>
public sealed partial class McpBudgetToolTests
{
    private const string Editor = "Menlo.User";

    [Test]
    public async Task GivenTwoNewGroupsAndOneThatExists_WhenAddingThemTwice()
    {
        await using Session session = await Session.StartAsync(fixture, roles: Editor);
        string beauty = Unique("Beauty");
        string hobbies = Unique("Hobbies");
        string[] names = [$" {beauty} ", "VEGETABLES", hobbies];

        ToolResult first = await session.CallAsync("add_product_groups", new { names });
        ToolResult again = await session.CallAsync("add_product_groups", new { names });

        first.IsError.ShouldBeFalse(first.Text);
        Names(first).ShouldBe([(beauty, true), ("Vegetables", false), (hobbies, true)]);
        Names(again).ShouldBe([(beauty, false), ("Vegetables", false), (hobbies, false)]);
        foreach (ToolResult answer in new[] { first, again })
        {
            string[] groups = [.. answer.Json.GetProperty("groups").EnumerateArray().Select(group => group.GetString()!)];
            groups.Count(group => group == beauty).ShouldBe(1);
            groups.ShouldContain(hobbies);
            groups.ShouldContain("Cleaning");
        }

        static (string, bool)[] Names(ToolResult answer) =>
            [.. answer.Json.GetProperty("names").EnumerateArray().Select(name => (name.GetProperty("name").GetString()!, name.GetProperty("added").GetBoolean()))];
    }

    [Test]
    [Arguments("Menlo.Reader")]
    [Arguments(null)]
    public async Task GivenSomeoneWhoMayNotEdit_WhenAddingAProductGroup(string? role)
    {
        await using Session session = await Session.StartAsync(fixture, roles: role is null ? [] : [role]);
        await using Session editor = await Session.StartAsync(fixture, roles: Editor);
        string name = Unique("Sneaky");

        ToolResult refused = await session.CallAsync("add_product_groups", new { names = new[] { name } });
        ToolResult after = await editor.CallAsync("add_product_groups", new { names = new[] { "Cleaning" } });

        refused.IsError.ShouldBeTrue();
        refused.Text.ShouldContain("Auth.CannotEdit");
        after.Text.ShouldNotContain(name);
    }

    [Test]
    public async Task GivenNamesThatCanNotBeUsed_WhenAddingProductGroups()
    {
        await using Session session = await Session.StartAsync(fixture, roles: Editor);
        string good = Unique("Good");

        ToolResult blank = await session.CallAsync("add_product_groups", new { names = new[] { good, " " } });
        ToolResult none = await session.CallAsync("add_product_groups", new { names = Array.Empty<string>() });
        ToolResult many = await session.CallAsync("add_product_groups", new { names = Enumerable.Range(1, 51).Select(number => $"{good} {number}") });
        ToolResult after = await session.CallAsync("add_product_groups", new { names = new[] { "Cleaning" } });

        blank.Text.ShouldContain("ProductGroup.InvalidName");
        none.Text.ShouldContain("1 to 50");
        many.Text.ShouldContain("1 to 50");
        after.Text.ShouldNotContain(good);
    }
}
