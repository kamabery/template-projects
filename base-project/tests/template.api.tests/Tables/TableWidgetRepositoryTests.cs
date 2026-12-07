using Azure;
using Azure.Data.Tables;
using NSubstitute;
using template.data;
using template.data.Repositories;

namespace template.api.tests.Tables;

/// <summary>
/// The repository a scaffold with no SQL database stores its Widgets in (spec B): one Azure Table, one partition, the
/// id as a zero-padded row key so rows come back in id order.
/// </summary>
public class TableWidgetRepositoryTests
{
    private static readonly DateOnly Day = new(2026, 12, 5);

    private readonly TableClient _table = Substitute.For<TableClient>();

    private TableWidgetRepository Repository() => new(_table);

    private static TableEntity Row(int id, string name, int quantity) =>
        new(TableWidgetRepository.Partition, TableWidgetRepository.RowKey(id))
        {
            ["Name"] = name,
            ["Quantity"] = quantity,
            ["UpdatedOn"] = Day.ToString("yyyy-MM-dd")
        };

    private void Rows(params TableEntity[] rows) =>
        _table.QueryAsync<TableEntity>(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => AsyncPageable<TableEntity>.FromPages([Page<TableEntity>.FromValues(rows, null, Substitute.For<Response>())]));

    [Fact]
    public async Task GetAll_maps_every_row_of_the_partition_to_a_widget()
    {
        Rows(Row(1, "Alpha", 18), Row(2, "Bravo", 3));

        var widgets = await Repository().GetAllAsync();

        widgets.Select(w => (w.Id, w.Name, w.Quantity, w.UpdatedOn, w.IsLowStock))
            .ShouldBe([(1, "Alpha", 18, Day, false), (2, "Bravo", 3, Day, true)]);
        _table.Received(1).QueryAsync<TableEntity>(
            $"PartitionKey eq '{TableWidgetRepository.Partition}'", Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Row_keys_sort_in_id_order()
    {
        string.CompareOrdinal(TableWidgetRepository.RowKey(9), TableWidgetRepository.RowKey(10)).ShouldBeLessThan(0);
    }

    [Fact]
    public async Task GetById_returns_the_row_when_it_exists()
    {
        _table.GetEntityIfExistsAsync<TableEntity>(TableWidgetRepository.Partition, TableWidgetRepository.RowKey(2),
                Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(Response.FromValue(Row(2, "Bravo", 3), Substitute.For<Response>()));

        var widget = await Repository().GetByIdAsync(2);

        widget.ShouldNotBeNull().Name.ShouldBe("Bravo");
    }

    [Fact]
    public async Task GetById_returns_null_when_there_is_no_row()
    {
        var missing = Substitute.For<NullableResponse<TableEntity>>();
        missing.HasValue.Returns(false);
        _table.GetEntityIfExistsAsync<TableEntity>(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(missing);

        (await Repository().GetByIdAsync(7)).ShouldBeNull();
    }

    [Fact]
    public async Task Add_gives_the_next_id_and_adds_the_row()
    {
        Rows(Row(1, "Alpha", 18), Row(4, "Delta", 2));
        var widget = new Widget { Name = "Echo", Quantity = 6, UpdatedOn = Day };

        var added = await Repository().AddAsync(widget);

        added.Id.ShouldBe(5);
        await _table.Received(1).AddEntityAsync(
            Arg.Is<TableEntity>(e => e.RowKey == TableWidgetRepository.RowKey(5) && (string)e["Name"] == "Echo"
                && (int)e["Quantity"] == 6 && (string)e["UpdatedOn"] == "2026-12-05"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Add_on_an_empty_table_starts_at_one()
    {
        Rows();

        (await Repository().AddAsync(new Widget { Name = "Alpha", Quantity = 1, UpdatedOn = Day })).Id.ShouldBe(1);
    }

    [Fact]
    public async Task Update_replaces_the_row()
    {
        await Repository().UpdateAsync(new Widget { Id = 3, Name = "Charlie", Quantity = 9, UpdatedOn = Day });

        await _table.Received(1).UpdateEntityAsync(
            Arg.Is<TableEntity>(e => e.RowKey == TableWidgetRepository.RowKey(3) && (int)e["Quantity"] == 9),
            ETag.All, TableUpdateMode.Replace, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Delete_removes_the_row()
    {
        await Repository().DeleteAsync(3);

        await _table.Received(1).DeleteEntityAsync(TableWidgetRepository.Partition, TableWidgetRepository.RowKey(3),
            Arg.Any<ETag>(), Arg.Any<CancellationToken>());
    }
}
