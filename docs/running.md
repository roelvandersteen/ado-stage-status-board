# Running the Stage Status Board

The board reads Azure DevOps with one personal access token (PAT) and has no sign-in of its own, so it is meant to
run on your own machine: with `dotnet run` or as a local container.

## 1. Create a personal access token

In Azure DevOps, open **User settings** → **Personal access tokens** → **New Token**:

1. **Organization:** the organization the pipelines live in.
2. **Expiration:** as short as is practical; once the token expires, the board says so above the tiles.
3. **Scopes:** *Custom defined* → **Build** → **Read**. Nothing else is needed.

Copy the token: it is shown once.

The board can only show pipelines the token can read. One token covers one organization.

## 2. Configuration

| Setting           | Required | Description                                                                         |
| :---------------- | :------- | :---------------------------------------------------------------------------------- |
| `AzureDevOps:Pat` | yes      | The personal access token. **Never commit it.**                                     |
| `AllowedHosts`    | no       | Host names the board answers to. Defaults to `localhost;127.0.0.1;[::1]`.           |

The app refuses to start when `AzureDevOps:Pat` is missing.

In environment variables, `:` becomes `__` (`AzureDevOps__Pat`). A file in `/run/secrets` is read as a setting named
after the file (`/run/secrets/AzureDevOps__Pat`), which keeps the token out of the environment and out of
`podman inspect`.

## 3. Run with `dotnet run`

```pwsh
cd src\AdoStageStatusBoard.Web
dotnet user-secrets set "AzureDevOps:Pat" "<personal access token>"
dotnet run
```

Then open `http://localhost:5000`. User secrets live in your user profile, outside the repository.

## 4. Run as a container

### Use the published image

Each version tag publishes an image for `linux/amd64` and `linux/arm64` to GitHub Container Registry:

```pwsh
podman pull ghcr.io/roelvandersteen/ado-stage-status-board:latest
```

`latest` and `1`, `1.2`, `1.2.3` follow stable releases; a pre-release such as `1.3.0-rc.1` only gets its own tag.
The image is public: no `podman login` or GitHub account is needed to pull it.

### Build the image yourself

Build the image with the .NET SDK (no Dockerfile needed):

```pwsh
dotnet publish src/AdoStageStatusBoard.Web -c Release --os linux --arch x64 /t:PublishContainer
```

This produces `ado-stage-status-board:latest` in the local Docker or Podman image store. (With Podman only, add
`-p:LocalRegistry=Podman`.) The image is based on `mcr.microsoft.com/dotnet/aspnet:10.0-alpine-extra`, listens on port
8080 and runs as a non-root user.

Use `ado-stage-status-board:latest` in place of `ghcr.io/roelvandersteen/ado-stage-status-board:latest` below.

### Start the container

Run it with the token mounted as a secret file and the port published on the loopback interface only:

```pwsh
$ProxyRootName='<your organization name (lowercase)>'
Write-Output -NoNewline '<personal access token>' | podman secret create AzureDevOps__Pat -

New-Item -Type Directory -Force "$HOME\.certs" | Out-Null

# This step is only required if you are behind a TLS-inspecting proxy
(Get-ChildItem Cert:\LocalMachine\Root,Cert:\CurrentUser\Root | Where-Object Subject -like "*$ProxyRootName*").ExportCertificatePem() | Set-Content "$HOME\.certs\$ProxyRootName-root.pem"

podman run -d --name stage-board `
  -p 127.0.0.1:8080:8080 `
  --secret AzureDevOps__Pat,target=/run/secrets/AzureDevOps__Pat `
  -v "$HOME/.certs:/certs:ro" `
  -e SSL_CERT_DIR=/etc/ssl/certs:/certs `
  ghcr.io/roelvandersteen/ado-stage-status-board:latest

start http://localhost:8080
```

With Docker, use a Compose `secrets:` entry or a read-only bind mount to the same
`/run/secrets/AzureDevOps__Pat` path. Behind a TLS-inspecting proxy, add a read-only
`volumes:` entry for `/certs` and set `SSL_CERT_DIR=/etc/ssl/certs:/certs` under
`environment:`.

To replace an expired token, recreate the secret and restart the container. Remove the
secret first:

```ps1
podman secret rm AzureDevOps__Pat
```

### Check the setup

Run the image once with `--check` to test the setup without starting the board. Use the same secret, volume and
environment as above, and optionally a run or pipeline URL to test the token with:

```pwsh
podman run --rm `
  --secret AzureDevOps__Pat,target=/run/secrets/AzureDevOps__Pat `
  -v "$HOME/.certs:/certs:ro" `
  -e SSL_CERT_DIR=/etc/ssl/certs:/certs `
  ghcr.io/roelvandersteen/ado-stage-status-board:latest `
  --check 'https://dev.azure.com/<organization>/<project>/_build?definitionId=<id>'
```

It reports each extra trusted certificate, the certificate chain of the TLS connection to Azure DevOps, and whether
the token can read the given pipeline or run. It exits with 0 when every check passes and 1 when one fails. The
certificate and TLS checks also run without a token or URL.

### When Azure DevOps cannot be used

When Azure DevOps rejects the token, or the TLS connection to it fails, the board shows one message above the tiles
and pauses all refreshes. It tries again with one run after 30 seconds, then waits twice as long after each failure,
up to five minutes. Once a request works again, every run is refreshed straight away. The log has one warning when the
problem starts and one line when it is resolved.

`/health/ready` answers 503 during such a problem, while `/health/live` stays 200 as long as the app runs.

At startup the board warns when the token starts or ends with whitespace or a line break. That usually means the
secret was written with a trailing newline: use `Write-Output -NoNewline` as shown above.

### Troubleshooting a TLS-inspecting proxy

When the tiles say *The secure connection to Azure DevOps failed*, check the container log (`podman logs stage-board`):

- At startup the board lists every certificate it found in `SSL_CERT_DIR` and `SSL_CERT_FILE` (the image's own
  `/etc/ssl/certs` is not listed). It warns about an empty file (the export filter matched nothing), a folder that does
  not exist (the volume is not mounted), and a certificate that has expired or is not a root CA.
- On a failed connection it logs the chain the server presented, with the status of each certificate. `UntrustedRoot`
  on the last certificate means its issuer is not in the mounted folder. `PartialChain` means an intermediate is
  missing. `RevocationStatusUnknown` or `OfflineRevocation` mean the proxy's revocation list cannot be reached from
  the container.

The exception that follows says the certificate was *rejected by the provided RemoteCertificateValidationCallback*.
The callback only logs the chain and leaves the decision to .NET's normal validation.

## 5. Publish a release

Tag a commit on `main` with a version and push the tag:

```pwsh
git tag v1.2.3
git push origin v1.2.3
```

CI builds and tests the tagged commit, then publishes the image. MinVer derives the app version from the same tag,
so the image's `org.opencontainers.image.version` label matches it. The board shows that version next to its
title, and the startup log line and `--check` output include it.

## Security notes

- **Anyone who can open the board sees what the token can see.** Keep the port bound to `127.0.0.1` (the
  `-p 127.0.0.1:8080:8080` above) and do not expose it on a network.
- The token is only added to requests to Azure DevOps. It is never logged and never sent to the browser.
- The board only answers to the host names in `AllowedHosts`, which stops a malicious web page from reading it through
  DNS rebinding. If you browse to it under another name, add that name, but never `*`.
- The container trusts every certificate in the mounted certificate folder. Put only the proxy's root CA there and
  keep the mount read-only (`:ro`).
- The page runs under a strict Content-Security-Policy (no inline script) and talks only to its own origin.
- Use a token with only the *Build (Read)* scope and a short expiry, and revoke it when you stop using the board.
