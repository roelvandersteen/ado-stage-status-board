# CLAUDE.md

Guidance for Claude Code when working in this repository. Keep it accurate to the codebase.

## Project overview

ADO Stage Status Board: an ASP.NET Core (.NET 10) app that shows one tile per Azure DevOps pipeline run,
coloured by the state of the `{environment}-{region}` stage. Read [docs/plan.md](docs/plan.md) before
implementing anything non-trivial.

## Solution structure

```text
AdoStageStatusBoard.slnx
├── src/
│   ├── AdoStageStatusBoard.Core/  # Pure logic: URL parsing, stage matching, state mapping. No infrastructure packages.
│   └── AdoStageStatusBoard.Web/   # Host: ADO client (PAT), refresh scheduler, minimal APIs, static board page
└── tests/
    └── AdoStageStatusBoard.Tests/ # xUnit v3 (MTP), NSubstitute
```

## Workflow

- All work goes through a GitHub issue and a pull request (`gh`); branch names `issue-<n>-<slug>`.
  Reference the issue in commits (`(#n)`) and close it from the PR body (`Closes #n`).
- PRs may be stacked: base a PR on the branch it builds on.
- Never add AI/tool attribution to commits, PR titles/bodies or comments.

## Conventions

- Central package management (`Directory.Packages.props`); pin every version there.
- `TreatWarningsAsErrors` is on; `.editorconfig` code style is enforced in the build.
- Logging: Serilog (`Serilog.AspNetCore`), configured from `appsettings.json`.
- Mocking: NSubstitute only — no Moq. Mapping: write it by hand — no AutoMapper/Mapperly.
- No optional `CancellationToken` parameters (`= default`); callers pass one explicitly.
- Use `record` for DTOs and value objects; primary constructors for DI.
- Repeated string values go into constants; prefer `nameof(...)` where it expresses the value.
- Say "TLS", not "SSL", in names, messages, logs and docs. Keep "SSL" only in external identifiers
  (`SSL_CERT_DIR`, `SslStream`, `SslPolicyErrors`, .NET's own exception text).
- Frontend: static files in `wwwroot`, vanilla ES modules, no build pipeline, no inline scripts (CSP).
- The Azure DevOps personal access token (`AzureDevOps:Pat`) never reaches the browser, logs or committed config.
  There is no sign-in: the board is localhost-only, guarded by `AllowedHosts` host filtering.

## Tests

- One test class per class under test; methods named `MethodName_StateUnderTest_ExpectedBehavior`.
- Arrange / Act / Assert with comments.
- Tests run on Microsoft.Testing.Platform: pass runner arguments after `--`
  (`dotnet test -- --filter-class "*StageMatcherTests*"`). A run that discovers zero tests is not green.
