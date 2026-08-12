# Engagifii Runtime Spike RCA Analyzer

.NET 8 CLI + Blazor Server app that reproduces evidence-based CPU/memory spike RCAs from Azure Monitor metrics + Application Insights.

## Quick start

```powershell
cd Engagifii.RcaAnalyzer
dotnet build
dotnet test

# CLI
az login
dotnet run --project src/Engagifii.RcaAnalyzer.Cli -- analyze `
  --plan asp-engagifii-production-auth `
  --from "2026-08-12T17:19:00" --to "2026-08-12T17:22:00" `
  --tz IST `
  --out ./reports/auth-spike.md

# Web (Blazor Server) — enterprise auth + Analyze + RCA report
dotnet run --project src/Engagifii.RcaAnalyzer.Web
```

### Authentication

Default local mode is `Authentication:Mode=Development` (cookie sign-in; first user becomes Administrator).

For production Entra ID:

1. Register an app in Microsoft Entra ID (web redirect `https://<host>/signin-oidc`).
2. Set `Authentication:Mode=EntraId` and fill `AzureAd:TenantId` / `AzureAd:ClientId`.
3. Prefer Managed Identity / DefaultAzureCredential for Azure resource access; never commit secrets.

Fill `KnownAppInsights` `AppId` / `ResourceId` in `appsettings.json` (or `appsettings.Local.json`) after lookup. Never commit secrets.

## Docs

- Product/implementation plan: `../rca-analyzer/PRD-and-implementation-plan.md`
