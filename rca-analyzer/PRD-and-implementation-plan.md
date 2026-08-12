# Product Requirements Document (PRD)  
# Engagifii Runtime Spike RCA Analyzer

**Status:** Draft for review  
**Owner:** Platform / Performance Engineering  
**Created:** 2026-08-12  
**Based on:** Production CRM CPU RCA (UpdateOrderSequence) + Auth CPU RCA (GetAllRoles)

---

## 1. Problem statement

Today, CPU/memory spike RCAs are done **manually** by engineers using:

- Azure Portal metrics charts
- Application Insights KQL (ad hoc)
- ARM REST metrics APIs
- Code inspection of hot endpoints
- Spreadsheets / canvases / chat write-ups

This is slow, error-prone (timezone mistakes, wrong AI resource, missing TenantId), and not repeatable. We need a **.NET application** that, given a time window and a target App Service / Application Insights resource, **generates the same evidence-based RCA report at runtime**.

### Pain learned from recent incidents

| Incident | Failure mode if done manually |
|---|---|
| CRM `UpdateOrderSequence` | Wrong assumptions about TenantId (CRM AI does not emit it); missed orphan dependency trees after Auto-Heal |
| Auth `GetAllRoles` | Misread portal clock as UTC when it was IST → empty telemetry window |
| Both | Competing APIs (`GET /notify`, high-count cheap APIs) look heavy by total duration until classified |

---

## 2. Product vision

> An internal .NET tool where an engineer selects **timezone + date/time range + Azure target (App Service Plan / App Service / Application Insights)**, clicks **Analyze**, and receives a structured **CPU/Memory Spike RCA report** with proven vs unproven findings, timeline, top APIs, tenant attribution (when available), concurrency, SQL fingerprints, and recommended next steps.

---

## 3. Goals and non-goals

### Goals

1. Reproduce the **quality** of our recent RCAs in minutes, not hours.
2. Make timezone handling (**UTC / IST**) explicit and hard to get wrong.
3. Support selecting **App Service Plan**, **Web App**, or **Application Insights** as analysis target.
4. Separate **PROVEN**, **STRONGLY SUPPORTED**, and **NOT AVAILABLE / NOT PROVEN**.
5. Export report (HTML / Markdown / JSON) for managers and incident tickets.
6. Use Azure AD auth (user or service principal) with least privilege.

### Non-goals (v1)

1. Auto-remediating production code or deploying fixes.
2. Full APM replacement (Datadog/New Relic parity).
3. Continuous always-on monitoring (alerts stay in Azure Monitor; this tool is **on-demand RCA**).
4. Guaranteed tenant attribution when telemetry does not contain TenantId/TenantCode.
5. Writing back to production databases.

---

## 4. Users and personas

| Persona | Needs |
|---|---|
| **Performance engineer** | Deep evidence: KQL, SQL text, concurrency, unexplained ms |
| **On-call / SRE** | Fast “what API / which tenant / which instance” |
| **Engineering manager** | Executive summary + confidence labels |
| **Dev lead (CRM/Auth)** | Link findings to code paths / modules |

---

## 5. Primary use cases

### UC1 — Analyze plan CPU spike from a portal screenshot

1. User picks timezone **IST**, start `2026-08-12 17:19`, end `17:22`.
2. User selects App Service Plan `asp-engagifii-production-auth`.
3. Tool converts to UTC, pulls plan CpuPercentage, maps hosted sites, resolves App Insights, runs request ranking.
4. Report concludes: `GetAllRoles` + `productperfection`.

### UC2 — CRM memory/CPU with Auto-Heal

1. User selects App Service `builtin-crm`, window around known spike.
2. Tool correlates Private Bytes, Auto-Heal cliff, UpdateOrderSequence ops (including orphan dependency trees).
3. Report marks TenantId as **NOT AVAILABLE** if customDimensions lack it.

### UC3 — Compare two windows / two apps

1. User runs analysis on CRM and Auth for same calendar day.
2. Side-by-side summary of top triggers.

### UC4 — Export for ticket

1. User exports Markdown/HTML into Azure DevOps / email.

---

## 6. Functional requirements

### 6.1 Input / selection

| ID | Requirement | Priority |
|---|---|---|
| FR-01 | Select timezone: **UTC** or **IST (UTC+05:30)**; store both display TZ and canonical UTC internally | P0 |
| FR-02 | Select start/end datetime (minute precision); optional “peak ± N minutes” helper | P0 |
| FR-03 | Select analysis target type: App Service Plan **or** Web App **or** Application Insights component | P0 |
| FR-04 | Browse/search Azure resources in configured subscription(s)/resource group(s) | P0 |
| FR-05 | Auto-resolve relationships: Plan → sites; Site → AI (via app settings IK/connection string match); Plan → metrics | P0 |
| FR-06 | Warn when portal-style local time might be confused with UTC (show both conversions) | P0 |
| FR-07 | Optional filters: role instance, URL contains, request name contains, minimum duration | P1 |

### 6.2 Data collection

| ID | Requirement | Priority |
|---|---|---|
| FR-10 | Pull Azure Monitor metrics: CpuPercentage, MemoryPercentage (plan); Requests, Http5xx, CpuTime, AverageResponseTime (app); Private Bytes / % Processor Time when available via AI performanceCounters | P0 |
| FR-11 | Query Application Insights: requests, dependencies, exceptions, traces, performanceCounters for window | P0 |
| FR-12 | Rank top APIs by total duration, count, max, p95; exclude or classify long-lived connections (`GET /notify`, SignalR result 101) | P0 |
| FR-13 | Detect concurrency: overlapping request intervals; max concurrent per API and overall | P0 |
| FR-14 | Per-request dependency gap analysis: `unexplainedMs = duration - sum(dep durations)` | P0 |
| FR-15 | Extract SQL dependency `data` text; detect fingerprints (e.g. `FROM [TenantPositionMaster]` with no WHERE; deep Include multi-statement patterns) | P0 |
| FR-16 | Tenant extraction: URL query (`tenantCode=`), customDimensions (`TenantId`/`TenantCode`), claims if present; mark **NOT AVAILABLE** when missing | P0 |
| FR-17 | Orphan dependency trees: SB/SQL patterns matching known APIs without completed request row (Auto-Heal loss) | P1 |
| FR-18 | Exceptions summary (OOM, SqlException, etc.) correlated to window | P0 |
| FR-19 | Activity log / autoscale events for plan in window | P1 |

### 6.3 Analysis / RCA engine

| ID | Requirement | Priority |
|---|---|---|
| FR-20 | Build incident timeline (metrics peaks + top API bursts) | P0 |
| FR-21 | Propose **primary trigger candidate** with confidence score and disproof criteria | P0 |
| FR-22 | Classify findings: Confirmed / Strongly supported / Amplifier / Recovery / Not proven | P0 |
| FR-23 | Built-in playbooks (extensible rules): e.g. UpdateOrderSequence full-table SELECT; GetAllRoles deep Include + high unexplained % | P0 |
| FR-24 | Worst-case theoretical calc helpers (optional, labeled theoretical) when row counts supplied | P2 |
| FR-25 | Competing API exclusion logic (high count, low duration ≠ CPU driver) | P0 |

### 6.4 Output / report

| ID | Requirement | Priority |
|---|---|---|
| FR-30 | On-screen report sections matching our RCA template (see §8) | P0 |
| FR-31 | Export Markdown, HTML, JSON | P0 |
| FR-32 | Persist analysis run history (who, when, target, window, conclusion) | P1 |
| FR-33 | Deep-link to Azure Portal metrics blade and AI query for the same window | P1 |
| FR-34 | Optional “copy KQL” for each section | P1 |

### 6.5 Security / ops

| ID | Requirement | Priority |
|---|---|---|
| FR-40 | Authenticate with Azure AD (interactive user **or** app registration / managed identity) | P0 |
| FR-41 | Never log instrumentation keys, connection strings, tokens, or full appsettings values | P0 |
| FR-42 | Read-only Azure roles preferred (`Reader` + AI Data Reader / Log Analytics Reader) | P0 |
| FR-43 | Audit local analysis runs; no production writes | P0 |
| FR-44 | Configurable allow-list of subscriptions/RGs | P0 |

---

## 7. Non-functional requirements

| ID | Requirement |
|---|---|
| NFR-01 | Typical analysis for a 15–30 minute window completes in **&lt; 2 minutes** under normal AI latency |
| NFR-02 | .NET **8** (LTS) recommended for the new tool (independent of prod Core 2.1 apps) |
| NFR-03 | Works on engineer Windows laptops; optional later host as internal Blazor/App Service |
| NFR-04 | Deterministic report structure for automation / regression of analyzers |
| NFR-05 | Graceful degradation when metrics empty, AI missing, or TenantId absent |
| NFR-06 | Unit-testable analyzers with fixture JSON from saved AI/metrics responses |

---

## 8. Report template (runtime output must include)

1. **Executive Summary** (2–4 paragraphs, confidence labels)
2. **Scope** (resource, window UTC + IST, instances)
3. **Incident Timeline**
4. **Metrics** (CPU / Memory / Requests / 5xx)
5. **Top APIs** (count, total/max/p95 duration, fails)
6. **Tenant Activity** (or NOT AVAILABLE)
7. **Concurrency**
8. **SQL / Dependency Findings**
9. **Gap Analysis** (in-process vs dependency time)
10. **Exceptions / Recycles / Auto-Heal**
11. **Competing Candidates**
12. **Root Cause Classification**
13. **Final RCA Conclusion** (one clear statement)
14. **Recommended Fix / Next Steps**
15. **Evidence catalog** (queries run, files/IDs)

---

## 9. Architecture (proposed)

```
┌─────────────────────────────────────────────────────────┐
│  UI (Phase 1: Blazor Server OR WPF/WinUI; Phase 2: Web) │
│  - Timezone + range picker                              │
│  - Resource picker                                      │
│  - Report viewer / export                               │
└───────────────────────┬─────────────────────────────────┘
                        │
┌───────────────────────▼─────────────────────────────────┐
│  Rca.Application                                        │
│  - AnalysisOrchestrator                                 │
│  - Playbooks / RuleEngine                               │
│  - ReportBuilder (Markdown/HTML/JSON)                   │
└───────────┬─────────────────────────────┬───────────────┘
            │                             │
┌───────────▼───────────┐     ┌───────────▼───────────────┐
│  Rca.Azure.Metrics    │     │  Rca.Azure.AppInsights    │
│  ARM Metrics API      │     │  AI Query REST API        │
│  Resource Graph       │     │  KQL templates            │
└───────────────────────┘     └───────────────────────────┘
            │                             │
            └─────────────┬───────────────┘
                          │
                Azure AD token credential
                (DefaultAzureCredential)
```

### Suggested solution structure

```
tools/Engagifii.RcaAnalyzer/
  Engagifii.RcaAnalyzer.sln
  src/
    Engagifii.RcaAnalyzer.Domain/          # models, enums, confidence
    Engagifii.RcaAnalyzer.Application/     # orchestration, playbooks
    Engagifii.RcaAnalyzer.Azure/           # metrics + AI clients
    Engagifii.RcaAnalyzer.Reporting/       # markdown/html/json
    Engagifii.RcaAnalyzer.Cli/             # `dotnet run -- analyze ...` (P0 delivery)
    Engagifii.RcaAnalyzer.Web/             # Blazor UI (P1)
  tests/
    Engagifii.RcaAnalyzer.Tests/           # fixtures from _rca_*.json
  docs/
    PRD-and-implementation-plan.md         # this document
```

**Recommendation:** Ship **CLI first** (fastest path to reproducible RCA), then Blazor UI for pickers/report viewing.

---

## 10. Playbooks (v1 built-ins)

### PB-CRM-UpdateOrderSequence

**Detect when:**

- Request name/url contains `tenantposition/update/sequence` **or**
- Orphan deps: SQL `FROM [TenantPositionMaster] AS [t]` with no WHERE + SB topic `crmtenantpositioncreated`

**Conclude:**

- Full-table client-side `Find(Func)` pattern class
- Concurrency amplifier
- TenantId often NOT AVAILABLE on CRM AI

### PB-Auth-GetAllRoles

**Detect when:**

- `GET Policies/GetAllRoles` dominates totalDur
- High unexplained %
- Optional: OOM exceptions correlated

**Conclude:**

- Deep Include + GetPermissions in-process CPU
- Tenant from URL `tenantCode=`
- Concurrent burst amplifier

### PB-Generic-HeavyApi

**Detect when:**

- One API &gt; 50% of sum(duration) in window
- unexplainedMs / duration &gt; 0.8
- Metrics CPU peak within ±2 minutes of API burst

---

## 11. UX sketch (CLI + later UI)

### CLI (P0)

```bash
dotnet rca --subscription <id> \
  --plan asp-engagifii-production-auth \
  --from "2026-08-12T17:19:00" --to "2026-08-12T17:22:00" \
  --tz IST \
  --out ./reports/auth-spike.md
```

```bash
dotnet rca --app builtin-crm \
  --from "2026-08-10T20:12:00Z" --to "2026-08-10T20:16:00Z" \
  --tz UTC \
  --out ./reports/crm-spike.json
```

### UI (P1)

1. Left: target picker + timezone toggle + datetime range  
2. Center: progress steps (Resolve → Metrics → AI → Analyze → Report)  
3. Right/main: rendered report with PROVEN/NOT PROVEN badges  
4. Top: Export buttons  

---

## 12. Implementation plan

### Phase 0 — Foundations (3–5 days)

- [ ] Create solution under `tools/Engagifii.RcaAnalyzer`
- [ ] Domain models: `AnalysisRequest`, `MetricSeries`, `AiRequestRow`, `Finding`, `RcaReport`
- [ ] Azure auth via `DefaultAzureCredential`
- [ ] Config: allow-listed subscriptions/RGs, known AI appId map (fallback when IK not in same RG)
- [ ] Import existing `_rca_*.json` / `_rca_auth2_*.json` as test fixtures

### Phase 1 — CLI MVP (1–2 weeks)  **shippable**

- [x] Resource resolution (plan/sites/AI)
- [x] Metrics pull + peak detection
- [x] AI top APIs, tenant split, concurrency, gap, SQL sample, exceptions
- [x] Generic playbook + CRM + Auth playbooks
- [x] Markdown + JSON report export
- [x] Timezone conversion utilities + dual display
- [x] Unit tests for analyzers using fixtures from CRM/Auth incidents
- [x] PrimarySuspect scored by unexplained-weighted duration + playbook promotion
- [x] Tenant attribution scoped to trigger API (not whole-window)

**Exit criteria:** Re-running CRM 2026-08-10 and Auth 2026-08-12 windows produces conclusions matching our manual RCAs (within known gaps). ✅ live demo 2026-08-12

### Phase 2 — Blazor UI (1–2 weeks)

- [x] Scaffold `Engagifii.RcaAnalyzer.Web` + shared `AddRcaAnalyzer` DI with CLI
- [x] Resource browse UI (allow-list scopes + plan/app/AI picker)
- [x] Range picker with UTC/IST toggle and dual clocks (+ peak ±N)
- [x] Live progress + report viewer (dashboard on dedicated `/report` route)
- [x] Left navigation shell (`/analyze` setup → `/report` results) with per-circuit session state
- [x] Export HTML (plus .md / .json / print-to-PDF / copy markdown)
- [ ] Run history (local SQLite or file store)
- [x] Surface PrimarySuspect / confidence badges matching CLI report sections
- [ ] “Copy KQL” and portal deep-links (FR-33/34)

### Phase 3 — Hardening (ongoing)

- [ ] Orphan dependency reconstruction
- [ ] Autoscale/activity log correlation
- [ ] More playbooks (Revenue OOM, ExportPeople, etc.)
- [ ] Optional hosting on internal App Service with MI
- [ ] Alert deep-link “Analyze this spike” from Azure workbook

---

## 13. Data contracts (high level)

```csharp
public sealed class AnalysisRequest
{
    public string SubscriptionId { get; init; }
    public TargetKind TargetKind { get; init; } // Plan | WebApp | AppInsights
    public string TargetResourceIdOrName { get; init; }
    public DateTimeOffset StartUtc { get; init; }
    public DateTimeOffset EndUtc { get; init; }
    public DisplayTimeZone DisplayTimeZone { get; init; } // Utc | Ist
}

public sealed class RcaReport
{
    public string ExecutiveSummary { get; init; }
    public IReadOnlyList<TimelineEvent> Timeline { get; init; }
    public IReadOnlyList<ApiRankingRow> TopApis { get; init; }
    public IReadOnlyList<TenantActivityRow> Tenants { get; init; }
    public IReadOnlyList<Finding> Findings { get; init; } // with Confidence
    public string FinalConclusion { get; init; }
    public IReadOnlyList<string> RecommendedActions { get; init; }
    public IReadOnlyList<EvidenceItem> Evidence { get; init; }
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
```

---

## 14. Risks and mitigations

| Risk | Mitigation |
|---|---|
| Wrong timezone interpretation | Always show UTC + IST; require explicit TZ on input |
| AI resource not in same RG / IK mismatch | Maintain known map; Resource Graph search by IK hash |
| TenantId missing (CRM) | Explicit NOT AVAILABLE; try URL/header/SQL param sources; never invent |
| Request telemetry lost after recycle | Orphan dependency playbook |
| Long-lived SignalR inflating rankings | Classifier for `/notify`, resultCode 101 |
| Metrics API empty aggregations | Retry Average vs Maximum; widen window; surface “metrics incomplete” |
| Secrets leakage in logs/exports | Redaction pipeline; never dump appsettings values |
| Over-claiming causation | Confidence enum + “what would disprove” section required |

---

## 15. Success metrics

1. Time to first useful RCA draft: **&lt; 10 minutes** for known apps (vs hours today)
2. **≥ 90%** agreement with manual RCA conclusions on historical fixtures (CRM Aug 10, Auth Aug 12)
3. Zero secret material in exported reports (automated scan)
4. Adoption: used on **≥ 3** future spikes within a quarter

---

## 16. Open questions (need product decisions)

1. **Delivery form for v1:** CLI only, or CLI + Blazor from day one?
2. **Hosting:** laptop tool vs internal website with Managed Identity?
3. **Scope of subscriptions:** production only, or include preview/support?
4. Should the tool **suggest code fix snippets** (read-only from local git repo path) or stay telemetry-only in v1?
5. Who owns the allow-list of App Insights appIds when ARM matching fails?

---

## 17. Recommended decision for kickoff

| Decision | Recommendation |
|---|---|
| v1 shape | **.NET 8 CLI** that outputs Markdown/JSON |
| Auth | `DefaultAzureCredential` (az login / VS / MI) |
| First playbooks | CRM UpdateOrderSequence + Auth GetAllRoles + Generic heavy API |
| UI | Blazor Server in Phase 2 after CLI proves accuracy on fixtures |
| Repo location | `tools/Engagifii.RcaAnalyzer` inside BE monorepo |

---

## 18. Immediate next engineering tasks (after PRD approval)

1. Confirm open questions in §16 with stakeholders.
2. Scaffold solution + domain models.
3. Implement timezone + metrics + AI clients.
4. Encode CRM/Auth fixtures as golden tests.
5. Implement Markdown report matching §8.
6. Demo: re-analyze Auth 11:45–11:55 UTC and CRM 20:12–20:16 UTC end-to-end.

---

## Appendix A — Known production mappings (seed config)

| Logical name | Azure resource | Notes |
|---|---|---|
| CRM plan | `asp-engagifii-production-crm` | hosts `builtin-crm` |
| CRM AI | `builtin-crm` (appId `1d9901af-…`) | TenantId often missing |
| Auth plan | `asp-engagifii-production-auth` | hosts `engagifii-authpolicy` only |
| Auth AI | appId `7ba6da2a-…` | may live outside prod RG; seed by appId |
| Identity AI | `engagifii-identity-services-live` | **not** the auth plan spike source |

## Appendix B — Reference manual RCAs

- CRM UpdateOrderSequence deep RCA / tenant attribution investigation (Aug 10, 2026)
- Auth GetAllRoles CPU spike RCA (Aug 12, 2026, IST-aligned window)
