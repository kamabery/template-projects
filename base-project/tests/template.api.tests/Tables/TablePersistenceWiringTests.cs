using Azure.Data.Tables;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using template.api.Startup;
using template.data;
using template.data.Repositories;

namespace template.api.tests.Tables;

/// <summary>
/// <c>Database:Provider=none</c> (spec B): no SQL database, so the Widgets live in an Azure Table reached by the same
/// <c>appdb</c> connection name - Azurite's connection string locally, the table endpoint (managed identity) deployed.
/// </summary>
public class TablePersistenceWiringTests
{
    private static ServiceProvider Services(string connection)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [DatabaseProvider.ConfigurationKey] = DatabaseProvider.None,
            [$"ConnectionStrings:{DatabaseProvider.ConnectionName}"] = connection,
        });
        builder.ConfigurePersistenceBuilder();
        return builder.Services.BuildServiceProvider();
    }

    [Fact]
    public void None_reads_widgets_from_a_table_and_registers_no_DbContext()
    {
        using var services = Services("UseDevelopmentStorage=true");
        using var scope = services.CreateScope();

        scope.ServiceProvider.GetRequiredService<IRepository<Widget>>().ShouldBeOfType<TableWidgetRepository>();
//#if (dbProvider != "none")
        // Workspace only: a none scaffold has no AppDbContext type at all, which says the same thing more strongly.
        scope.ServiceProvider.GetService<AppDbContext>().ShouldBeNull();
//#endif
    }

    [Theory]
    [InlineData("UseDevelopmentStorage=true", "http://127.0.0.1:10002/devstoreaccount1/widgets")]
    [InlineData("https://stscaffold.table.core.windows.net/", "https://stscaffold.table.core.windows.net/widgets")]
    public void The_table_is_named_for_the_entity_on_the_connections_account(string connection, string uri)
    {
        using var services = Services(connection);

        services.GetRequiredKeyedService<TableClient>(TableWidgetRepository.TableName).Uri.ToString().ShouldBe(uri);
    }

    [Fact]
    public void The_widgets_table_is_keyed_so_the_flag_registrars_table_is_never_it()
    {
        using var services = Services("UseDevelopmentStorage=true");

        services.GetService<TableClient>().ShouldBeNull();
    }

    [Fact]
    public void None_is_its_own_provider_not_postgres()
    {
        DatabaseProvider.IsNone("NONE").ShouldBeTrue();
        DatabaseProvider.IsNone(DatabaseProvider.Postgres).ShouldBeFalse();
    }
}
