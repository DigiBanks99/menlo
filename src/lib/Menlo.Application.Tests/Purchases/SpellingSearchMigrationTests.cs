using Menlo.Application.Common;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Purchases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Menlo.Application.Tests.Purchases;

/// <summary>
/// The migration that adds the search by spelling, run by a user who owns the database and is no superuser.
/// </summary>
[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
public sealed class SpellingSearchMigrationTests(PersistenceFixture fixture)
{
    private const string MigrationBefore = "20261231035710_AddInsightTexts";

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AnEmptyDatabaseGetsTheSearch()
    {
        await using ServiceProvider services = await OwnDatabaseAsync("search_empty");
        await using AsyncServiceScope scope = services.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<MenloDbContext>().Database.MigrateAsync(Cancellation);

        (await scope.ServiceProvider.GetRequiredService<IProductSearch>().FindAsync("MILK", Cancellation)).ShouldBeEmpty();
    }

    [Test]
    public async Task SpellingsFromBeforeAreFoundToo()
    {
        await using ServiceProvider services = await OwnDatabaseAsync("search_filled");
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        MenloDbContext context = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        await context.Database.GetService<IMigrator>().MigrateAsync(MigrationBefore, Cancellation);
        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO purchases.products (id, name) VALUES ('00000000-0000-0000-0000-00000000000a', 'Konfyt');
             INSERT INTO purchases.spellings (id, shop_key, text, product_id, added_product, added_group)
             SELECT gen_random_uuid(), 'shop', text, '00000000-0000-0000-0000-00000000000a', false, false
             FROM unnest(ARRAY['PNP TOM PRSV', 'PEPPER BLK', 'PNP', 'CHKRS -']) AS text;
             """,
            Cancellation);

        await context.Database.MigrateAsync(Cancellation);

        (await context.Spellings.AsNoTracking().Select(spelling => new { spelling.Text, spelling.ComparedText }).ToListAsync(Cancellation))
            .ShouldAllBe(spelling => spelling.ComparedText == Lib.Purchases.ValueObjects.ComparedText.Of(spelling.Text));
        LikelyProduct found = (await scope.ServiceProvider.GetRequiredService<IProductSearch>().FindAsync("CHK TOM PRSV 1KG", Cancellation)).ShouldHaveSingleItem();
        (found.Name, found.Score).ShouldBe(("Konfyt", 1));
    }

    private async Task<ServiceProvider> OwnDatabaseAsync(string name)
    {
        await using (NpgsqlConnection server = new(fixture.ConnectionStringOf("postgres")))
        {
            await server.OpenAsync(Cancellation);
            foreach (string sql in new[] { $"CREATE ROLE {name} LOGIN PASSWORD '{name}' NOSUPERUSER", $"CREATE DATABASE {name} OWNER {name}" })
            {
                await using NpgsqlCommand command = new(sql, server);
                await command.ExecuteNonQueryAsync(Cancellation);
            }
        }

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:menlo"] = new NpgsqlConnectionStringBuilder(fixture.ConnectionStringOf(name)) { Username = name, Password = name }.ConnectionString
        });
        builder.AddMenloApplication();

        return builder.Services.BuildServiceProvider();
    }
}
