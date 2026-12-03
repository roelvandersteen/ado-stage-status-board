# ADO Stage Status Board

A tiled dashboard that follows a release across many Azure DevOps pipeline runs. Paste a list of
pipeline or run URLs, pick an environment and region, and every tile shows the state of the matching
`{environment}-{region}` stage, refreshed automatically within the Azure DevOps rate limits.

- Sign-in with Microsoft Entra ID; every Azure DevOps call uses the signed-in user's own token.
- Pipeline URLs follow their latest run on `main`; run URLs show that run.
- Environment and region are dropdowns; switching them is instant and kept in the page URL for sharing.
- Clicking a tile opens the run in Azure DevOps.

See [the plan](docs/plan.md) for the design and [running the board](docs/running.md) for the Entra app
registration, configuration and container instructions.

## Build and test

```bash
dotnet build
dotnet test
```

Requires the .NET 10 SDK. Tests run on Microsoft.Testing.Platform (xUnit v3).

## License

[MIT-0](LICENSE)
