namespace Engagifii.RcaAnalyzer.Persistence;

public static class CorrelationIds
{
    public static string NewRca() =>
        $"RCA-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(0, 1_000_000):D6}";

    public static string New(string prefix) =>
        $"{prefix}-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(0, 1_000_000):D6}";
}
