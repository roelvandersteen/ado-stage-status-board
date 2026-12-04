# ADO Stage Status Board

A tiled dashboard that follows a release across many Azure DevOps pipeline runs. Paste a list of
pipeline or run URLs, pick an environment and region, and every tile shows the state of the matching
`{environment}-{region}` stage, refreshed automatically within the Azure DevOps rate limits.

- Reads Azure DevOps with one personal access token (Build: Read); meant to run on your own machine.
- Pipeline URLs follow their latest run on `main`; run URLs show that run.
- Environment and region are dropdowns; switching them is instant and kept in the page URL for sharing.
- Clicking a tile opens the run in Azure DevOps.
- A URL may be followed by a comment (`https://… Hotfix for the login outage`, at most 200 characters); its tile
  then shows a marker that opens the comment.
- Paste any text, such as a release note or chat message: only lines starting with `https://dev.azure.com` are used.

See [the plan](docs/plan.md) for the design and [running the board](docs/running.md) for creating the token,
configuration and container instructions. Released images are public at
`ghcr.io/roelvandersteen/ado-stage-status-board`.

## Build and test

```bash
dotnet build
dotnet test
```

Requires the .NET 10 SDK. Tests run on Microsoft.Testing.Platform (xUnit v3).

## License

[MIT-0](LICENSE)
