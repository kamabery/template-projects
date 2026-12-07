using System.Collections.Concurrent;
using template.data;
using template.data.Repositories;

namespace template.api.tests.Tables;

/// <summary>
/// The API suite's store under <c>dbProvider none</c>: TableWidgetRepository's behaviour (ids are the highest plus one,
/// rows in id order, a missing delete is a no-op) without Azurite, so the suite needs no Docker.
/// </summary>
public sealed class InMemoryWidgetRepository : IRepository<Widget>
{
    private readonly ConcurrentDictionary<int, Widget> _rows = new();
    private readonly Lock _adding = new();

    public Task<IReadOnlyList<Widget>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Widget>>([.. _rows.Values.OrderBy(w => w.Id)]);

    public Task<Widget?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_rows.GetValueOrDefault(id));

    public Task<Widget> AddAsync(Widget entity, CancellationToken cancellationToken = default)
    {
        lock (_adding)
        {
            entity.Id = _rows.IsEmpty ? 1 : _rows.Keys.Max() + 1;
            _rows[entity.Id] = entity;
        }

        return Task.FromResult(entity);
    }

    public Task UpdateAsync(Widget entity, CancellationToken cancellationToken = default)
    {
        _rows[entity.Id] = entity;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        _rows.TryRemove(id, out _);
        return Task.CompletedTask;
    }
}
