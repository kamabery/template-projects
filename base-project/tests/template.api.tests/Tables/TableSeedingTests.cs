using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using template.api.Startup;
using template.data;
using template.data.Repositories;

namespace template.api.tests.Tables;

/// <summary>
/// Development startup under <c>Database:Provider=none</c>: the table is created and seeded through the repository,
/// with the same staleness rule as the EF seeder (WidgetSeederTests).
/// </summary>
public class TableSeedingTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);

    private readonly IRepository<Widget> _widgets = Substitute.For<IRepository<Widget>>();

    private static Widget Widget(int id, DateOnly updatedOn) => new() { Id = id, Name = $"W{id}", Quantity = 1, UpdatedOn = updatedOn };

    [Fact]
    public async Task An_empty_store_gets_five_rows()
    {
        _widgets.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);

        await WidgetSeeder.SeedAsync(_widgets);

        await _widgets.Received(5).AddAsync(Arg.Any<Widget>(), Arg.Any<CancellationToken>());
        await _widgets.DidNotReceiveWithAnyArgs().DeleteAsync(default);
    }

    [Fact]
    public async Task A_stale_store_is_rewritten()
    {
        _widgets.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Widget(1, Today.AddDays(-3)), Widget(2, Today.AddDays(-4))]);

        await WidgetSeeder.SeedAsync(_widgets);

        await _widgets.Received(1).DeleteAsync(1, Arg.Any<CancellationToken>());
        await _widgets.Received(1).DeleteAsync(2, Arg.Any<CancellationToken>());
        await _widgets.Received(5).AddAsync(Arg.Any<Widget>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_store_touched_today_is_left_alone()
    {
        _widgets.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Widget(1, Today)]);

        await WidgetSeeder.SeedAsync(_widgets);

        await _widgets.DidNotReceiveWithAnyArgs().AddAsync(default!);
        await _widgets.DidNotReceiveWithAnyArgs().DeleteAsync(default);
    }

    [Fact]
    public async Task Development_startup_creates_the_table_then_seeds_it()
    {
        var table = Substitute.For<TableClient>();
        table.QueryAsync<TableEntity>(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => AsyncPageable<TableEntity>.FromPages([Page<TableEntity>.FromValues([], null, Substitute.For<Response>())]));

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [DatabaseProvider.ConfigurationKey] = DatabaseProvider.None,
            [$"ConnectionStrings:{DatabaseProvider.ConnectionName}"] = "UseDevelopmentStorage=true",
        });
        builder.ConfigurePersistenceBuilder();
        builder.Services.AddKeyedSingleton(TableWidgetRepository.TableName, table);
        await using var app = builder.Build();

        await app.InitializeDatabaseAsync();

        table.ReceivedCalls().Select(c => c.GetMethodInfo().Name).Where(n => n != nameof(TableClient.QueryAsync))
            .ShouldBe([nameof(TableClient.CreateIfNotExistsAsync), .. Enumerable.Repeat(nameof(TableClient.AddEntityAsync), 5)]);
        await table.Received(5).AddEntityAsync(Arg.Any<TableEntity>(), Arg.Any<CancellationToken>());
    }
}
