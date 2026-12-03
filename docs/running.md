# Running the Stage Status Board

The board signs users in with Microsoft Entra ID and calls Azure DevOps with each user's own delegated token. That
needs a one-time app registration, after which the app runs locally with `dotnet run` or as a container.

## 1. Register the app in Entra ID

Register the app in the tenant that backs your Azure DevOps organization (Azure portal → **Microsoft Entra ID** →
**App registrations** → **New registration**):

1. **Name:** e.g. `Stage Status Board`.
2. **Supported account types:** *Accounts in this organizational directory only* (single tenant).
3. **Redirect URI:** platform **Web**, then add every address you will run the board on, each with the `/signin-oidc` path:

   | How you run it                     | Redirect URI                           |
   | :--------------------------------- | :------------------------------------- |
   | `dotnet run` (https profile)       | `https://localhost:7243/signin-oidc`   |
   | `dotnet run` (http)                | `http://localhost:5243/signin-oidc`    |
   | Container on port 8080             | `http://localhost:8080/signin-oidc`    |
   | Hosted behind a reverse proxy      | `https://<your-host>/signin-oidc`      |

   Entra accepts plain `http` only for `localhost`. Browse to `localhost`, not `127.0.0.1`, so the redirect URI matches.
4. **Front-channel logout URL** (optional): `<base address>/signout-callback-oidc`.
5. **Certificates & secrets** → **New client secret**. Copy the value: it is shown once. A certificate works too
   (`AzureAd:ClientCredentials`, see the Microsoft.Identity.Web docs).
6. **API permissions** → **Add a permission** → **Azure DevOps** → **Delegated permissions** → `user_impersonation`.
   If your tenant requires it, have an administrator **grant admin consent**; otherwise each user consents at first sign-in.
7. Optional hardening: in **Enterprise applications** → the app → **Properties**, set **Assignment required** to *Yes* and
   assign the users or groups that may use the board.

Note the **Directory (tenant) ID** and **Application (client) ID** from the overview page.

## 2. Configuration

| Setting                        | Required | Description                                                                          |
| :----------------------------- | :------- | :----------------------------------------------------------------------------------- |
| `AzureAd:TenantId`             | yes      | Directory (tenant) ID.                                                               |
| `AzureAd:ClientId`             | yes      | Application (client) ID.                                                             |
| `AzureAd:ClientSecret`         | yes¹     | Client secret. **Never commit it.**                                                  |
| `AzureAd:Instance`             | no       | Defaults to `https://login.microsoftonline.com/`.                                    |
| `AzureDevOps:Scope`            | no       | Defaults to `499b84ac-1321-427f-aa17-267ca6975798/user_impersonation`.               |
| `DataProtection:KeysDirectory` | no       | Directory for the keys that encrypt the session cookie; see *Sessions and restarts*. |

¹ Or a certificate under `AzureAd:ClientCredentials`.

The app refuses to start, naming the missing settings, when the tenant, client or credential is missing.

In environment variables, `:` becomes `__` (`AzureAd__TenantId`). In a container, a file in `/run/secrets` is read as a
setting named after the file (`/run/secrets/AzureAd__ClientSecret`), which keeps the secret out of the environment.

## 3. Run with `dotnet run`

```bash
cd src/AdoStageStatusBoard.Web
dotnet user-secrets set "AzureAd:TenantId" "<tenant id>"
dotnet user-secrets set "AzureAd:ClientId" "<client id>"
dotnet user-secrets set "AzureAd:ClientSecret" "<client secret>"
dotnet run --launch-profile https
```

Then open `https://localhost:7243`. User secrets live in your user profile, outside the repository.

## 4. Run as a container

Build the image with the .NET SDK (no Dockerfile needed):

```bash
dotnet publish src/AdoStageStatusBoard.Web -c Release --os linux --arch x64 /t:PublishContainer
```

This produces `ado-stage-status-board:latest` in the local Docker or Podman image store. (With Podman only, add
`-p:LocalRegistry=Podman`.) The image is based on `mcr.microsoft.com/dotnet/aspnet:10.0-alpine-extra`, listens on port
8080 and runs as a non-root user.

Run it with the secret mounted as a file and the port published on the loopback interface only:

```bash
printf '%s' '<client secret>' | podman secret create board_client_secret -

podman run -d --name stage-board \
  -p 127.0.0.1:8080:8080 \
  -e AzureAd__TenantId='<tenant id>' \
  -e AzureAd__ClientId='<client id>' \
  --secret board_client_secret,target=/run/secrets/AzureAd__ClientSecret \
  -v stage-board-keys:/keys -e DataProtection__KeysDirectory=/keys \
  ado-stage-status-board:latest
```

Open `http://localhost:8080`. With Docker, use a Compose `secrets:` entry or a read-only bind mount to the same
`/run/secrets/AzureAd__ClientSecret` path.

## Sessions and restarts

- Access and refresh tokens are kept **in memory** on the server, per user. After a restart the board shows
  *Your session has expired — Sign in again*; following the link signs in again, usually without a prompt.
- The session cookie is encrypted with data protection keys. Without `DataProtection:KeysDirectory` the keys live
  inside the container, so a new container also invalidates existing cookies. Mount a volume to keep them.
- The in-memory token cache assumes **one instance**. Running several replicas needs a distributed token cache
  (Microsoft.Identity.Web supports Redis and SQL Server) and shared data protection keys.

## Behind a reverse proxy

The app honours `X-Forwarded-For` and `X-Forwarded-Proto`, so the sign-in redirect uses the public `https` address.
By default ASP.NET Core trusts forwarded headers only from loopback. When the proxy is elsewhere (another container,
another host), set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` or restrict it to the proxy's address. Register the public
`https://<host>/signin-oidc` redirect URI.

## Security notes

- Each Azure DevOps call uses the signed-in user's token, so the board shows only what that user may see. Cached run
  data is partitioned per user and never served to anyone else.
- The browser never receives a token: only an `HttpOnly`, `Secure` session cookie.
- The page runs under a strict Content-Security-Policy (no inline script) and talks only to its own origin.
- Keep the container port bound to `127.0.0.1` unless you put it behind an HTTPS reverse proxy.
