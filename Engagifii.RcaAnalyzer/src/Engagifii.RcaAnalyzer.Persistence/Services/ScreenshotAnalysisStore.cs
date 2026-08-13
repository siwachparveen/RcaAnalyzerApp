using Engagifii.RcaAnalyzer.Domain.Screenshot;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Engagifii.RcaAnalyzer.Persistence.Services;

public interface IScreenshotAnalysisStore
{
    Task<ScreenshotAnalysis> CreateAsync(ScreenshotAnalysis entity, CancellationToken cancellationToken = default);
    Task<ScreenshotAnalysis?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task UpdateAsync(ScreenshotAnalysis entity, CancellationToken cancellationToken = default);
}

public sealed class ScreenshotAnalysisStore : IScreenshotAnalysisStore
{
    private readonly RcaDbContext _db;

    public ScreenshotAnalysisStore(RcaDbContext db) => _db = db;

    public async Task<ScreenshotAnalysis> CreateAsync(ScreenshotAnalysis entity, CancellationToken cancellationToken = default)
    {
        _db.ScreenshotAnalyses.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);
        return entity;
    }

    public Task<ScreenshotAnalysis?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _db.ScreenshotAnalyses.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task UpdateAsync(ScreenshotAnalysis entity, CancellationToken cancellationToken = default)
    {
        _db.ScreenshotAnalyses.Update(entity);
        await _db.SaveChangesAsync(cancellationToken);
    }
}
