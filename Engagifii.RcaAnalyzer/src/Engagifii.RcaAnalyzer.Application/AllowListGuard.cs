using Engagifii.RcaAnalyzer.Application.Configuration;
using Microsoft.Extensions.Options;

namespace Engagifii.RcaAnalyzer.Application;

public sealed class AllowListGuard
{
    private readonly RcaAnalyzerOptions _options;

    public AllowListGuard(IOptions<RcaAnalyzerOptions> options) => _options = options.Value;

    public void EnsureAllowed(string subscriptionId, string? resourceGroup)
    {
        if (_options.AllowedScopes.Count == 0)
        {
            return; // open if not configured (local dev); CLI still requires explicit subscription
        }

        var ok = _options.AllowedScopes.Any(s =>
            string.Equals(s.SubscriptionId, subscriptionId, StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrWhiteSpace(s.ResourceGroup) ||
             string.IsNullOrWhiteSpace(resourceGroup) ||
             string.Equals(s.ResourceGroup, resourceGroup, StringComparison.OrdinalIgnoreCase)));

        if (!ok)
        {
            var allowed = string.Join(", ",
                _options.AllowedScopes.Select(s => $"{s.SubscriptionId}/{s.ResourceGroup}"));
            throw new InvalidOperationException(
                $"Subscription/RG `{subscriptionId}/{resourceGroup}` is not in the allow-list. Allowed: {allowed}");
        }
    }
}
