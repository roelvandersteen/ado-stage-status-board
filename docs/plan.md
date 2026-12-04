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
- Each URL may be followed by a **comment**, separated by whitespace and cut to 200 characters. Tiles with a
  comment show a marker that opens the comment in a popup. Comments stay in the page; only the URLs reach the API.
- Arbitrary text may be pasted: only lines starting with `https://dev.azure.com` are kept, every other line is
  ignored. Applying the list rewrites it to just the kept lines.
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
Browser (localhost) ──► AdoStageStatusBoard.Web ──(personal access token)──► dev.azure.com
   ▲                      │  RefreshScheduler (BackgroundService)
   │ polls /api/board     │  RunTracker (shared run cache)
   └──────────────────────┤  AdoClient + rate-limit tracking
                          └► AdoStageStatusBoard.Core: URL parsing, stage matching, state mapping
```

- **AdoStageStatusBoard.Core** — pure logic, no infrastructure: URL parsing, stage matching, timeline
  → tile-state mapping, domain records.
- **AdoStageStatusBoard.Web** — host, Azure DevOps client, refresh scheduler, cache,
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
`Retry-After`. The board has one identity (its personal access token), and the design keeps well inside that:

- **Browsers never trigger Azure DevOps calls.** They poll our own `/api/board` (every ~10 s), which
  reads the cache. Only the scheduler talks to Azure DevOps.
- **One refresh loop per run**, shared by every open board tab. A run that no tab has requested for a few
  minutes is dropped from the schedule; a hidden tab stops polling.
- **Adaptive intervals:** a stage running ~20 s; queued, pending or awaiting approval ~60 s; completed ~5 min
  (a stage can still be re-run); pipeline → latest-run resolution ~2 min.
- **Bounded concurrency** (at most four requests in flight) with jitter, so a board of 50 runs does not burst.
- **Header-driven backoff:** a `Retry-After` pauses all refreshes for the given time; `X-RateLimit-Delay` or a
  low `X-RateLimit-Remaining` multiplies the intervals until the headers clear.

## 4. Authentication and credential safety

The board authenticates to Azure DevOps with **one personal access token** (scope *Build: Read*) and has no
sign-in of its own. It is meant to run locally, directly or as a container.

- The token comes from user-secrets, the environment (`AzureDevOps__Pat`) or a secret file
  (`/run/secrets/AzureDevOps__Pat`) — never from committed configuration. The app refuses to start without it.
- It is added to outgoing Azure DevOps requests only (a delegating handler on the typed `HttpClient`); it is
  never logged and never sent to the browser. The page talks only to its own API.
- **Reachable from this machine only:** run it on `localhost` or publish the container port on `127.0.0.1`.
  Anyone who can open the board sees what the token can see.
- **Host filtering** (`AllowedHosts` = `localhost`, `127.0.0.1`, `[::1]`) rejects requests carrying any other
  host name, which stops DNS-rebinding pages from reading the board through the browser.
- The board API takes a JSON body, so another site cannot trigger refreshes with a plain form post (a
  cross-site JSON request needs a CORS preflight, which the app never grants).
- Strict Content-Security-Policy (no inline script), `X-Frame-Options: DENY`, `nosniff`, no referrer.

An earlier iteration used Microsoft Entra ID sign-in with per-user delegated tokens; it was replaced by the
personal access token to keep the tool simple to run.

## 5. Delivery

Each step is a GitHub issue and a pull request; PRs are stacked where they build on each other.

1. **Core logic** — URL parsing, stage matching, timeline → tile-state mapping, tested with recorded
   timeline fixtures.
2. **Azure DevOps client** — typed `HttpClient`, rate-limit header tracking and backoff state.
3. **Authentication** — first Entra sign-in with per-user tokens, later replaced by a server-side personal
   access token (#18); security headers.
4. **Refresh scheduler and board API** — run cache, adaptive intervals, `/api/board` endpoint.
5. **Board UI** — URL list, dropdowns, tile grid, client-side filtering, query-string state, open run in a
   new tab.
6. **Container image and run documentation** — `dotnet publish` container and local run instructions.
