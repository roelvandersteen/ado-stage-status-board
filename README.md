# ADO Stage Status Board

A tiled dashboard that follows a release across many Azure DevOps pipeline runs. Paste a list of
pipeline or run URLs, pick an environment and region, and every tile shows the state of the matching
`{environment}-{region}` stage, refreshed automatically within the Azure DevOps rate limits.

See [the plan](docs/plan.md) for the design.

## Build and test

```bash
dotnet build
dotnet test
```

Requires the .NET 10 SDK. Tests run on Microsoft.Testing.Platform (xUnit v3).

## License

[MIT-0](LICENSE)
