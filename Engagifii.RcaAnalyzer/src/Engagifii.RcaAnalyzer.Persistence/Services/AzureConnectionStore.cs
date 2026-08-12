using Engagifii.RcaAnalyzer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Engagifii.RcaAnalyzer.Persistence.Services;

public interface IAzureConnectionStore
{
    Task<IReadOnlyList<AzureConnection>> ListAsync(bool includeArchived = false, CancellationToken cancellationToken = default);
    Task<AzureConnection?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<AzureConnection?> GetTrackedAsync(Guid id, CancellationToken cancellationToken = default);
    Task<AzureConnection> AddAsync(AzureConnection connection, CancellationToken cancellationToken = default);
    Task UpdateAsync(AzureConnection connection, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

public sealed class AzureConnectionStore : IAzureConnectionStore
{
    private readonly RcaDbContext _db;

    public AzureConnectionStore(RcaDbContext db) => _db = db;

    public async Task<IReadOnlyList<AzureConnection>> ListAsync(bool includeArchived = false, CancellationToken cancellationToken = default)
    {
        var q = _db.AzureConnections.AsNoTracking().AsQueryable();
        if (!includeArchived)
        {
            q = q.Where(c => !c.IsArchived);
        }

        return await q.OrderBy(c => c.Environment).ThenBy(c => c.Name).ToListAsync(cancellationToken);
    }

    public Task<AzureConnection?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _db.AzureConnections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<AzureConnection?> GetTrackedAsync(Guid id, CancellationToken cancellationToken = default) =>
        _db.AzureConnections.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task<AzureConnection> AddAsync(AzureConnection connection, CancellationToken cancellationToken = default)
    {
        _db.AzureConnections.Add(connection);
        await _db.SaveChangesAsync(cancellationToken);
        return connection;
    }

    public async Task UpdateAsync(AzureConnection connection, CancellationToken cancellationToken = default)
    {
        _db.AzureConnections.Update(connection);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        _db.SaveChangesAsync(cancellationToken);
}
