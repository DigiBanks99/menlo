using Menlo.AI.Extensions;
using Menlo.AI.Interfaces;
using Menlo.Api.Antiforgery;
using Menlo.Api.Auth;
using Menlo.Api.Auth.Endpoints;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.ForwardedHeaders;
using Menlo.Api.Insights;
using Menlo.Api.Mcp;
using Menlo.Api.OpenApi;
using Menlo.Api.Purchases;
using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Menlo.Api.Ui;
using Menlo.Api.Ui.Receipts;
using Menlo.Application.Common;
using Microsoft.AspNetCore.Mvc;
using Scalar.AspNetCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();

builder.AddServiceDefaults();

builder
    .AddMenloAuthentication()
    .AddMenloMcp()
    .AddMenloForwardedHeaders()
    .AddMenloAntiforgery()
    .AddMenloUi()
    .AddMenloAi()
    .AddMenloOpenApi()
    .AddMenloBudget()
    .AddMenloInsights()
    .AddMenloReceipts()
    .AddMenloPurchases()
    .AddMenloStatements()
    .AddMenloRentalUnits()
    .AddMenloApplication();

// Outside a publish the UI library's CSS, scripts and fonts are served from the build output, not wwwroot
builder.WebHost.UseStaticWebAssets();

WebApplication app = builder.Build();

app.UseForwardedHeaders();

app.UseHttpsRedirection();

app.UseStaticFiles();

app.UseMenloAntiforgery()
    .UseMenloSecurityHeaders()
    .UseAuthentication()
    .UseAuthorization()
    .UseSession()
    .UseMenloFeatureFlags()
    .UseMenloBudgetConflicts()
    .UseMenloMcpCaller()
    .UseMenloUserContext();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

// Map authentication endpoints (public, no auth required)
app.MapAuthEndpoints();

// The MCP endpoint claude.ai connects to, behind its own bearer scheme (off unless Features:Mcp is on)
app.MapMenloMcp();

// Protected API endpoints
RouteGroupBuilder apiGroup = app
    .MapGroup("/api")
    .WithTags("Menlo API")
    .RequireAuthorization(MenloPolicies.RequireAuthenticated);

// Budget endpoints
apiGroup.MapBudgetEndpoints();
apiGroup.MapRentalUnitEndpoints();

// Receipt endpoints
apiGroup.MapReceiptEndpoints();
apiGroup.MapReceiptEvents();

// Purchase endpoints
apiGroup.MapPurchaseEndpoints();

// Add simple AI health check endpoint
apiGroup
    .MapGet("/ai/health", async ([FromServices] IChatService chatService, CancellationToken cancellationToken) =>
    {
        try
        {
            string response = await chatService.GetResponseAsync("Hello, respond with 'AI service is working'", cancellationToken);
            return Results.Ok(new { Status = "Healthy", Response = response });
        }
        catch (Exception ex)
        {
            return Results.Problem($"AI service unavailable: {ex.Message}");
        }
    })
    .WithName("GetAiHealth")
    .WithSummary("Gets the health status of the AI service");

app.MapDefaultEndpoints();
app.MapMenloUi();

await app.MigrateDatabaseAsync();

app.Run();
