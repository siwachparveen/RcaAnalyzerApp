namespace Engagifii.RcaAnalyzer.Domain;

public enum TargetKind
{
    AppServicePlan,
    WebApp,
    AppInsights
}

public enum DisplayTimeZone
{
    Utc,
    Ist
}

public enum Confidence
{
    Confirmed,
    StronglySupported,
    Amplifier,
    RecoveryMechanism,
    NotProven,
    NotAvailable
}

public enum ApiClassification
{
    Normal,
    LongLivedConnection,
    CheapHighVolume,
    PrimarySuspect
}

public enum MetricAggregation
{
    Average,
    Maximum,
    Total,
    Count
}
