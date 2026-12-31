using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Ui.Purchases;
using Menlo.Application.Purchases;
using Menlo.Lib.Purchases.Errors;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace Menlo.Api.Mcp;

/// <summary>
/// The tool for product groups. They don't belong to a budget, so it takes no year and no version, unlike the other write
/// tools (<see cref="ToolList"/>).
/// </summary>
[McpServerToolType]
public sealed class PurchaseTools
{
    private const int MostNames = 50;

    [McpServerTool(Name = "add_product_groups", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description("Adds groups for the products the household buys, such as 'Vegetables' or 'Cleaning'. They have nothing to do with budget categories, and belong to no year. A name that exists already, whatever its capitals, adds nothing, so the call can be repeated. Answers names with each name you gave and whether it was added now (added: false when the group existed already), and groups with the names of all the groups. When a name can't be used the call is refused and nothing is saved. There is no tool that renames, joins or removes a group: a member does that in the Menlo app. Only a member who may edit the budget can call it.")]
    public static async Task<ProductGroupsAnswer> AddProductGroups(
        ProductGroups groups,
        ProductBrowser browser,
        IHttpContextAccessor accessor,
        IAuthorizationService authorization,
        [Description("The names of the groups, 1 to 50 of them, each of up to 100 characters.")] IReadOnlyList<string> names,
        CancellationToken cancellationToken)
    {
        if (accessor.HttpContext?.User is not { } caller || !(await authorization.AuthorizeAsync(caller, MenloPolicies.CanEditBudget)).Succeeded)
        {
            throw new McpException("Auth.CannotEdit: You can view the budget but not change it, so you can't add groups. Nothing was saved.");
        }

        if (names is not { Count: > 0 and <= MostNames })
        {
            throw new McpException($"names must list 1 to {MostNames} names. Nothing was saved.");
        }

        Result<IReadOnlyList<AskedGroup>, PurchaseError> asked = await groups.AddAsync(names, cancellationToken);
        if (asked.IsFailure)
        {
            throw new McpException($"{asked.Error.Code}: {asked.Error.Message} Nothing was saved.");
        }

        GroupCounts all = await browser.GroupsAsync(cancellationToken);

        return new ProductGroupsAnswer(
            [.. asked.Value.Select(group => new ProductGroupItem(group.Name, group.Added))],
            [.. all.Groups.Select(group => group.Name)]);
    }
}

/// <summary>What <c>add_product_groups</c> answers.</summary>
/// <param name="Names">Each name that was given, in the same order, as the group is called.</param>
/// <param name="Groups">The names of all the groups.</param>
public sealed record ProductGroupsAnswer(IReadOnlyList<ProductGroupItem> Names, IReadOnlyList<string> Groups);

/// <summary>A group that was asked for, and whether it was added now or existed already.</summary>
public sealed record ProductGroupItem(string Name, bool Added);
