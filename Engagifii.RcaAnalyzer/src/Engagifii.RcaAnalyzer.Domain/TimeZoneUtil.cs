namespace Engagifii.RcaAnalyzer.Domain;

public static class TimeZoneUtil
{
    public static readonly TimeSpan IstOffset = TimeSpan.FromHours(5.5);
    public const string IstId = "India Standard Time";

    public static DisplayTimeZone ParseDisplayTimeZone(string value)
    {
        if (string.Equals(value, "UTC", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "Z", StringComparison.OrdinalIgnoreCase))
        {
            return DisplayTimeZone.Utc;
        }

        if (string.Equals(value, "IST", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "India Standard Time", StringComparison.OrdinalIgnoreCase))
        {
            return DisplayTimeZone.Ist;
        }

        throw new ArgumentException("Timezone must be UTC or IST.", nameof(value));
    }

    /// <summary>
    /// Parses a local datetime string in the selected display timezone into UTC.
    /// Accepts ISO-8601 with Z/offset (honors explicit offset) or naive local wall time.
    /// </summary>
    public static DateTimeOffset ParseToUtc(string input, DisplayTimeZone displayTz)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);

        if (DateTimeOffset.TryParse(input, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dto) &&
            (input.EndsWith("Z", StringComparison.OrdinalIgnoreCase) ||
             input.Contains('+') ||
             input.LastIndexOf('-') > 10))
        {
            return dto.ToUniversalTime();
        }

        if (!DateTime.TryParse(input, null, System.Globalization.DateTimeStyles.AssumeLocal | System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var local))
        {
            throw new FormatException($"Could not parse datetime '{input}'.");
        }

        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        var offset = displayTz == DisplayTimeZone.Ist ? IstOffset : TimeSpan.Zero;
        return new DateTimeOffset(unspecified, offset).ToUniversalTime();
    }

    public static DateTimeOffset ToIst(DateTimeOffset utc) =>
        utc.ToUniversalTime().ToOffset(IstOffset);

    public static string FormatDual(DateTimeOffset utc) =>
        $"{utc.ToUniversalTime():yyyy-MM-dd HH:mm:ss} UTC / {ToIst(utc):yyyy-MM-dd HH:mm:ss} IST";

    public static IReadOnlyList<string> BuildTimezoneWarnings(
        string rawFrom,
        string rawTo,
        DisplayTimeZone displayTz,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        var warnings = new List<string>
        {
            $"Input interpreted as {displayTz}. Window: {FormatDual(startUtc)} → {FormatDual(endUtc)}."
        };

        var hasExplicitOffset = rawFrom.EndsWith("Z", StringComparison.OrdinalIgnoreCase) ||
                                rawTo.EndsWith("Z", StringComparison.OrdinalIgnoreCase) ||
                                rawFrom.Contains('+') || rawTo.Contains('+');

        if (displayTz == DisplayTimeZone.Ist && !hasExplicitOffset)
        {
            warnings.Add(
                "Portal screenshots for Engagifii often show IST. If the chart was actually UTC, re-run with --tz UTC.");
        }

        if (displayTz == DisplayTimeZone.Utc && !hasExplicitOffset)
        {
            warnings.Add(
                "You selected UTC. If the portal clock was IST, the telemetry window will be empty or wrong — re-run with --tz IST.");
        }

        if (endUtc <= startUtc)
        {
            warnings.Add("End time is not after start time.");
        }

        return warnings;
    }
}
