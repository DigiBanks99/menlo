using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Application.Common.Interceptors;
using Menlo.Application.Common.Stamps;
using Menlo.Application.GlobalVariables;
using Menlo.Application.Insights;
using Menlo.Application.Purchases;
using Menlo.Application.Receipts;
using Menlo.Application.Statements;
using Menlo.Application.Users;
using Menlo.Lib.Auth.Abstractions;
using Menlo.Lib.Common;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.Insights;
using Menlo.Lib.Purchases;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Menlo.Application.Common;

public static class ServiceCollectionExtensions
{
    public static IHostApplicationBuilder AddMenloApplication(this IHostApplicationBuilder builder)
    {
        builder.Services
            .AddSingleton(TimeProvider.System)
            .AddScoped<CurrentUser>()
            .AddScoped<IAuditStampFactory>(sp => new AuditStampFactory(sp.ResolveCurrentUser(), sp.GetRequiredService<TimeProvider>()))
            .AddScoped<ISoftDeleteStampFactory>(sp => new SoftDeleteStampFactory(sp.ResolveCurrentUser(), sp.GetRequiredService<TimeProvider>()))
            .AddScoped<BudgetVersionInterceptor>()
            .AddScoped<AuditingInterceptor>()
            .AddScoped<SoftDeleteInterceptor>()
            .AddDbContext<MenloDbContext>((sp, options) =>
            {
                IConfiguration config = sp.GetRequiredService<IConfiguration>();
                string connectionString = config.GetConnectionString("menlo")
                                          ?? throw new InvalidOperationException(
                                              "Connection string 'menlo' is not configured.");

                NpgsqlConnectionStringBuilder csBuilder = new(connectionString);

                if (!HasExplicitSslMode(connectionString))
                {
                    csBuilder.SslMode = ShouldDisableSsl(builder.Environment, csBuilder)
                        ? SslMode.Disable
                        : SslMode.Require;
                }

                connectionString = csBuilder.ConnectionString;

                options
                    .UseNpgsql(connectionString, npgsql => npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                    .UseSnakeCaseNamingConvention()
                    .AddInterceptors(
                        sp.GetRequiredService<BudgetVersionInterceptor>(),
                        sp.GetRequiredService<AuditingInterceptor>(),
                        sp.GetRequiredService<SoftDeleteInterceptor>())
                    .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
            });

        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<IUserContext>(sp => sp.GetRequiredService<MenloDbContext>());
        builder.Services.AddScoped<IBudgetContext>(sp => sp.GetRequiredService<MenloDbContext>());
        builder.Services.AddScoped<IReceiptContext>(sp => sp.GetRequiredService<MenloDbContext>());
        builder.Services.AddScoped<IStatementContext>(sp => sp.GetRequiredService<MenloDbContext>());
        builder.Services.AddScoped<IGlobalVariableContext>(sp => sp.GetRequiredService<MenloDbContext>());
        builder.Services.AddScoped<IInsightsContext>(sp => sp.GetRequiredService<MenloDbContext>());
        builder.Services.AddScoped<IPurchaseContext>(sp => sp.GetRequiredService<MenloDbContext>());
        builder.Services.AddScoped<IGlobalVariables, GlobalVariableStore>();
        builder.Services.AddScoped<IGlobalVariableObserver, InflationObserver>();
        builder.Services.AddScoped<IGlobalVariableObserver, InterestRateObserver>();
        builder.Services.AddScoped<IPurchases, PurchaseStore>();
        builder.Services.AddScoped<ItemSorting>();
        builder.Services.AddScoped<SpellingSearch>();
        builder.Services.AddSingleton<MeaningSearch>();
        builder.Services.AddScoped<IProductSearch, ProductSearch>();
        builder.Services.AddScoped<SearchMatching>();
        builder.Services.AddScoped<ProductCorrections>();
        builder.Services.AddScoped<ProductGroups>();
        builder.Services.AddScoped<HouseholdHistoryQuery>();
        builder.Services.AddScoped<LineSuggestionsQuery>();
        builder.Services.AddScoped<PutAwayInsights>();
        builder.Services.AddScoped<KeptInsights>();
        builder.Services.AddScoped<KeptTexts>();
        builder.Services.AddScoped<IInflationRates, InflationRates>();
        builder.Services.AddScoped<UserProvisioningService>();
        builder.Services.AddScoped<IUserProvisioningService>(sp => sp.GetRequiredService<UserProvisioningService>());
        builder.Services.AddSingleton<UserProfileUpdates>();
        builder.Services.AddSingleton(sp => new EntraTenant(sp.GetRequiredService<IConfiguration>()["AzureAd:TenantId"] ?? string.Empty));
        builder.Services.AddScoped<IUserContextProvider, UserContextProvider>();

        return builder;
    }

    /// <summary>
    /// Applies any pending EF Core migrations. Call this during application startup
    /// before the host begins serving requests. Throws on failure so the process exits
    /// with a non-zero code and the container is marked unhealthy.
    /// </summary>
    public static async Task MigrateDatabaseAsync(
        this IHost host,
        CancellationToken cancellationToken = default)
    {
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        IConfiguration config = scope.ServiceProvider.GetRequiredService<IConfiguration>();

        if (config.GetValue<bool>("Menlo:SkipMigration"))
        {
            return;
        }

        MenloDbContext db = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }

    private static bool HasExplicitSslMode(string connectionString)
    {
        return connectionString.Contains("SSL Mode", StringComparison.OrdinalIgnoreCase)
               || connectionString.Contains("SslMode", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldDisableSsl(IHostEnvironment environment, NpgsqlConnectionStringBuilder connectionStringBuilder)
    {
        if (environment.IsDevelopment())
        {
            return true;
        }

        string? host = connectionStringBuilder.Host;

        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
               || string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
               || string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase);
    }

    // The signed-in user the request middleware recorded, else the system user (no HTTP user, or code outside a request).
    private static UserId ResolveCurrentUser(this IServiceProvider sp) =>
        sp.GetRequiredService<CurrentUser>().Value?.UserId ?? SystemUser.Id;
}


