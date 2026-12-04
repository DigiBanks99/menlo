using Menlo.Lib.Auth.Entities;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace Menlo.Api.Mcp;

/// <summary>The tools Claude can call.</summary>
[McpServerToolType]
public sealed class MenloTools
{
    /// <summary>Who Claude is acting as.</summary>
    [McpServerTool(Name = "who_am_i", ReadOnly = true)]
    [Description("Returns the Menlo member Claude is acting as: their user id, display name and email. Call it before mapping anything to payers.")]
    public static WhoAmIResult WhoAmI(IHttpContextAccessor accessor)
    {
        User caller = accessor.HttpContext?.Items[McpDefaults.CallerItemKey] as User
            ?? throw new McpException("Auth.McpUserNotFound: Sign in to Menlo in the browser first.");

        return new WhoAmIResult(caller.Id.Value, caller.DisplayName, caller.Email);
    }
}

/// <summary>The member behind the connector.</summary>
public sealed record WhoAmIResult(Guid UserId, string DisplayName, string Email);
