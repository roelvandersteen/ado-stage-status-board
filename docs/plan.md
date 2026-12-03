# ADO Stage Status Board — Plan

A small web application that follows a release across many Azure DevOps pipeline runs. Given a list of
pipeline (run) URLs plus an environment and region, it shows one tile per run, coloured by the state of
the stage that deploys to that environment and region. Tiles refresh themselves without exceeding the
Azure DevOps rate limits.

## 1. Functional scope

### Input

- A list of Azure DevOps URLs, one per line. Two kinds are accepted:
  - **Run URLs** — `https://dev.azure.com/{org}/{project}/_build/results?buildId={id}`
    (also the legacy `https://{org}.visualstudio.com/{project}/...` host).
  - **Pipeline (definition) URLs** — `https://dev.azure.com/{org}/{project}/_build?definitionId={id}`.
    These follow the **latest run on `main`** (`refs/heads/main`), re-resolved periodically so a new
    run replaces the old one on the board.
- An **environment**: `Dev`, `Stg`, `Beta`, `Lt`, `Prd`.
- A **region**: `WE`, `CUS`, `CN3`. Defaults to `WE`. Every environment/region combination is valid.

Environment and region are two dropdowns. Changing them re-filters the board instantly: the backend
already holds every stage of every run, so filtering costs no Azure DevOps calls.

The full selection lives in the page URL (`?env=Prd&region=CUS&url=...&url=...`), so a board can be bookmarked
and shared. The URL never contains credentials.

### Stage matching

Stages are named `{environment}-{region}`, but YAML stage identifiers cannot contain `-`, so the same
stage may surface as `Dev-WE` (display name) or `Dev_WE` / `DevWE` (identifier). Matching therefore
**ignores separators entirely**: both the candidate and the timeline record's `name` and `identifier`
are reduced to their letters and digits and compared case-insensitively.

Region may be missing from the stage name, in which case it means `WE`:

1. Look for a stage matching `{env}{region}` (separators ignored).
2. Only when the selected region is `WE` and step 1 found nothing, fall back to a stage named `{env}`.

### Tiles

- At least 1920 px wide screens; 6–8 tiles per row and about 6 rows fit without scrolling, which covers
  a release (never more than ~50 runs, usually far fewer). **No paging.**
- Tiles are small. The essential content is the **pipeline definition name** and the **state colour**
  (with a short state label for accessibility). Secondary details — run number, branch, start time or
  duration — appear only when there is room.
- **Clicking a tile opens the pipeline run in a new tab** (`target="_blank" rel="noopener"`).
- The board shows "last updated" and a visible indicator when Azure DevOps is throttling us.

| Tile state                 | Source                                                               |
| :------------------------- | :------------------------------------------------------------------- |
| Not started                | stage `state = pending`, no pending approval                         |
| Waiting for approval       | a `Checkpoint.Approval` child of the stage is `inProgress`           |
| Running                    | stage `state = inProgress`                                           |
| Succeeded                  | `result = succeeded`                                                 |
| Succeeded with issues      | `result = succeededWithIssues`                                       |
| Failed                     | `result = failed`                                                    |
| Canceled                   | `result = canceled` or `abandoned`                                   |
| Skipped                    | `result = skipped`                                                   |
| Stage not in this pipeline | no stage matched                                                     |
| Error                      | the run could not be read (404, 401/403, invalid URL), with a reason |

## 2. Architecture

ASP.NET Core (.NET 10), single host, no database.

```text
Browser ──(cookie)──► AdoStageStatusBoard.Web ──(user's Entra token)──► dev.azure.com
   ▲                    │  Entra sign-in (Microsoft.Identity.Web)
   │ polls /api/board   │  RefreshScheduler (BackgroundService)
   └────────────────────┤  per-user RunCache
                        │  AdoClient + rate-limit-aware handler
                        └► AdoStageStatusBoard.Core: URL parsing, stage matching, state mapping
```

- **AdoStageStatusBoard.Core** — pure logic, no infrastructure: URL parsing, stage matching, timeline
  → tile-state mapping, domain records.
- **AdoStageStatusBoard.Web** — host, authentication, Azure DevOps client, refresh scheduler, cache,
  minimal API endpoints and the static board page (vanilla JS, no build pipeline).
- **AdoStageStatusBoard.Tests** — xUnit v3 on Microsoft.Testing.Platform, NSubstitute, recorded timeline
  JSON fixtures.

### Azure DevOps calls

| Purpose                     | Endpoint                                                                                         |
| :-------------------------- | :----------------------------------------------------------------------------------------------- |
| Run metadata                | `GET {org}/{project}/_apis/build/builds/{buildId}?api-version=7.1`                               |
| Stage states                | `GET {org}/{project}/_apis/build/builds/{buildId}/timeline?api-version=7.1`                      |
| Latest `main` run of a pipe | `GET {org}/{project}/_apis/build/builds?definitions={id}&branchName=refs/heads/main&$top=1&...`  |

The timeline holds every stage, job, task and checkpoint record; only `Stage` and `Checkpoint.Approval`
records are kept.

## 3. Rate limiting

Azure DevOps allows each identity 200 TSTUs per sliding five-minute window and reports its position
through `X-RateLimit-Limit`, `X-RateLimit-Remaining`, `X-RateLimit-Delay`, `X-RateLimit-Reset` and
`Retry-After`. The design keeps well inside that:

- **Browsers never trigger Azure DevOps calls.** They poll our own `/api/board` (every ~10 s), which
  reads the cache. Only the scheduler talks to Azure DevOps.
- **One refresh loop per (user, run)**, shared by all of that user's tabs. A run that no tab has
  requested for a few minutes is dropped from the schedule.
- **Adaptive intervals:** running or awaiting approval ~20 s; not started ~60 s; completed ~5 min (a
  stage can still be re-run); pipeline → latest-run resolution ~2 min.
- **Bounded concurrency** (a few requests at a time per user) with jitter, so a board of 50 runs does
  not burst.
- **Header-driven backoff:** a `Retry-After` pauses that user's schedule for the given time;
  `X-RateLimit-Delay` or a low `X-RateLimit-Remaining` multiplies the intervals until the headers clear.
- Rate-limit headers are tracked per user, matching how Azure DevOps meters them.

## 4. Authentication and credential isolation

Microsoft Entra ID sign-in from the start, for both local and hosted runs:

- `Microsoft.Identity.Web` with the authorization-code flow (confidential client). The app requests the
  delegated Azure DevOps scope (`499b84ac-1321-427f-aa17-267ca6975798/.default`, with the app registration
  granted *Azure DevOps → user_impersonation*).
- **Backend-for-frontend:** access and refresh tokens stay in the server-side token cache, keyed by the
  user's Entra object id. The browser only holds an `HttpOnly; Secure; SameSite` session cookie.
- **Every Azure DevOps call uses the signed-in user's own token**, so Azure DevOps enforces that user's
  permissions and rate limit.
- **The run cache is partitioned per user.** Data fetched with one user's token is never served to
  another user, even for the same run.
- The client secret (or certificate) comes from user-secrets, an environment variable or a mounted
  secret file — never from committed configuration.
- Hardening: strict Content-Security-Policy (no inline script), anti-forgery on state-changing requests,
  no tokens or `Authorization` headers in logs, tenant-restricted app registration.

Running locally (directly or as a container) uses the same sign-in, with `http://localhost:{port}/signin-oidc`
registered as a redirect URI.

## 5. Delivery

Each step is a GitHub issue and a pull request; PRs are stacked where they build on each other.

1. **Core logic** — URL parsing, stage matching, timeline → tile-state mapping, tested with recorded
   timeline fixtures.
2. **Azure DevOps client** — typed `HttpClient`, rate-limit header tracking and backoff state.
3. **Entra sign-in** — Microsoft.Identity.Web, per-user token acquisition for Azure DevOps, security
   headers.
4. **Refresh scheduler and board API** — per-user cache, adaptive intervals, `/api/board` endpoint.
5. **Board UI** — URL list, dropdowns, tile grid, client-side filtering, query-string state, open run in a
   new tab.
6. **Container image and run documentation** — `dotnet publish` container, local run instructions,
   Entra app registration guide.
