# Running the Stage Status Board

The board reads Azure DevOps with one personal access token (PAT) and has no sign-in of its own, so it is meant to
run on your own machine: with `dotnet run` or as a local container.

## 1. Create a personal access token

In Azure DevOps, open **User settings** → **Personal access tokens** → **New Token**:

1. **Organization:** the organization the pipelines live in.
2. **Expiration:** as short as is practical; the board shows an error on every tile once the token expires.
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

```bash
cd src/AdoStageStatusBoard.Web
dotnet user-secrets set "AzureDevOps:Pat" "<personal access token>"
dotnet run --launch-profile https
```

Then open `https://localhost:7243`. User secrets live in your user profile, outside the repository.

## 4. Run as a container

### Use the published image

Each version tag publishes an image for `linux/amd64` and `linux/arm64` to GitHub Container Registry:

```bash
podman pull ghcr.io/roelvandersteen/ado-stage-status-board:latest
```

`latest` and `1`, `1.2`, `1.2.3` follow stable releases; a pre-release such as `1.3.0-rc.1` only gets its own tag.
The image is public: no `podman login` or GitHub account is needed to pull it.

Use `ghcr.io/roelvandersteen/ado-stage-status-board:latest` in place of `ado-stage-status-board:latest` below.

### Build the image yourself

Build the image with the .NET SDK (no Dockerfile needed):

```bash
dotnet publish src/AdoStageStatusBoard.Web -c Release --os linux --arch x64 /t:PublishContainer
```

This produces `ado-stage-status-board:latest` in the local Docker or Podman image store. (With Podman only, add
`-p:LocalRegistry=Podman`.) The image is based on `mcr.microsoft.com/dotnet/aspnet:10.0-alpine-extra`, listens on port
8080 and runs as a non-root user.

Run it with the token mounted as a secret file and the port published on the loopback interface only:

```bash
printf '%s' '<personal access token>' | podman secret create board_pat -

podman run -d --name stage-board \
  -p 127.0.0.1:8080:8080 \
  --secret board_pat,target=/run/secrets/AzureDevOps__Pat \
  ado-stage-status-board:latest
```

Open `http://localhost:8080`. With Docker, use a Compose `secrets:` entry or a read-only bind mount to the same
`/run/secrets/AzureDevOps__Pat` path.

To replace an expired token, recreate the secret and restart the container.

## 5. Publish a release

Tag a commit on `main` with a version and push the tag:

```bash
git tag v1.2.3
git push origin v1.2.3
```

CI builds and tests the tagged commit, then publishes the image. MinVer derives the app version from the same tag,
so the image's `org.opencontainers.image.version` label matches it.

### First release only: make the package public

GitHub Container Registry creates every new package as **private**, even for a public repository, and the visibility can
only be changed on github.com. After the first image is published, once:

1. Open the repository on GitHub → **Packages** → **ado-stage-status-board** → **Package settings**.
2. Under **Danger Zone**, choose **Change visibility** → **Public**.

This cannot be undone: a public package cannot be made private again. Later releases go to the same package and stay
public. The image's `org.opencontainers.image.source` label links the package to this repository, so it appears there
and the workflow keeps write access to it.

Check that it worked from a machine that is not logged in to ghcr.io:

```bash
podman logout ghcr.io
podman pull ghcr.io/roelvandersteen/ado-stage-status-board:latest
```

## Security notes

- **Anyone who can open the board sees what the token can see.** Keep the port bound to `127.0.0.1` (the
  `-p 127.0.0.1:8080:8080` above) and do not expose it on a network.
- The token is only added to requests to Azure DevOps. It is never logged and never sent to the browser.
- The board only answers to the host names in `AllowedHosts`, which stops a malicious web page from reading it through
  DNS rebinding. If you browse to it under another name, add that name, but never `*`.
- The page runs under a strict Content-Security-Policy (no inline script) and talks only to its own origin.
- Use a token with only the *Build (Read)* scope and a short expiry, and revoke it when you stop using the board.
