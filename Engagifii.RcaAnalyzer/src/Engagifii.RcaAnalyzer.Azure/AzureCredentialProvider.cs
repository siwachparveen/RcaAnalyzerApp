using Azure.Core;
using Azure.Identity;
using Azure.ResourceManager;
using Engagifii.RcaAnalyzer.Application.Configuration;
using Microsoft.Extensions.Options;

namespace Engagifii.RcaAnalyzer.Azure;

public sealed class AzureCredentialProvider
{
    private readonly Lazy<TokenCredential> _credential = new(() => new DefaultAzureCredential());

    public TokenCredential Credential => _credential.Value;

    public ArmClient CreateArmClient() => new(Credential);
}

public static class AzureResourceId
{
    public static string Subscription(string subscriptionId) =>
        $"/subscriptions/{subscriptionId}";

    public static string ResourceGroup(string subscriptionId, string resourceGroup) =>
        $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroup}";

    public static bool TryParseName(string resourceIdOrName, out string name)
    {
        name = resourceIdOrName;
        if (!resourceIdOrName.Contains('/'))
        {
            return true;
        }

        var parts = resourceIdOrName.Split('/', StringSplitOptions.RemoveEmptyEntries);
        name = parts[^1];
        return !string.IsNullOrWhiteSpace(name);
    }
}

public sealed class ScopeValidator
{
    private readonly RcaAnalyzerOptions _options;

    public ScopeValidator(IOptions<RcaAnalyzerOptions> options) => _options = options.Value;

    public void EnsureAllowed(string subscriptionId, string? resourceGroup)
    {
        if (_options.AllowedScopes.Count == 0)
        {
            return;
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
