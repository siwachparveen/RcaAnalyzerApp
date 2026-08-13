using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Engagifii.RcaAnalyzer.Persistence;

/// <summary>
/// SQLite has no native DateTimeOffset type and refuses to translate comparisons or ORDER BY on it.
/// Storing a UTC-normalized string keeps those queries server-side, because the fixed-width format
/// sorts identically to chronological order. The layout matches the EF Core SQLite default so rows
/// written before this converter was introduced remain readable and comparable.
/// </summary>
public sealed class SqliteDateTimeOffsetConverter : ValueConverter<DateTimeOffset, string>
{
    private const string UtcFormat = "yyyy-MM-dd HH:mm:ss.fffffff";

    public SqliteDateTimeOffsetConverter()
        : base(
            value => value.ToUniversalTime().ToString(UtcFormat, CultureInfo.InvariantCulture) + "+00:00",
            value => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind))
    {
    }
}
