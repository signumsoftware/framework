# Signum.Authorization.AppGrants

Lets external Apps (web apps, CLIs, MCP clients) act **on behalf of a user**, never with more rights than the user:

- **App**: an OAuth client registered in the application (`AppEntity`).
- **Grant**: one user's consent for one App (`GrantEntity`).
- The App calls the usual Signum API with a **delegated Signum token**: the user's role ∩ the App's role, plus whatever the Host adds through mixins (Agile360: the domains of the Grant).

## Two alternatives

Dashed arrows are browser redirects, solid arrows are direct requests and responses.

### A. The identity provider issues the App's tokens (not implemented)

```mermaid
sequenceDiagram
    participant App as App X
    participant IdP as Entra / OpenID
    participant S as Signum app
    App-->>IdP: 1. Redirect to sign-in
    IdP-->>App: 2. Redirect back with code
    App->>IdP: 3. /token (code, PKCE)
    IdP->>App: 4. Access token, azp = App X
    App->>S: 5. Exchange the token
    S->>App: 6. Signum token (user ∩ App)
    App->>S: 7. Generic API calls
```

Every App needs an app registration in each customer's tenant, password-only installations get no Apps, and the consent in the Signum app is a separate step.

### B. The Signum application is the authorization server (implemented)

```mermaid
sequenceDiagram
    participant App as App X
    participant S as Signum app
    participant L as Login method
    App-->>S: 1. Redirect to /authorize (PKCE)
    S-->>L: 2. Sign in (password: no hop)
    L-->>S: Signed in
    Note over S: 3. Consent (Grant)
    S-->>App: 4. Redirect back with code
    App->>S: 5. /token (code, PKCE, secret)
    S->>App: 6. Signum token + refresh token
    App->>S: 7. Generic API calls
```

Apps are registered once, in the application. Any login method works (password, Entra, B2C, OpenID, Windows AD), sign-in and consent happen in one visit, and the protocol is done by [OpenIddict](https://github.com/openiddict/openiddict-core) (Apache-2.0).

|  | A. Identity provider | B. Signum app (implemented) |
|---|---|---|
| App registered | in every tenant | once, in the application |
| Login methods | only the identity provider | all of the application |
| Consent | separate link | part of the sign-in |
| App secrets, redirect URLs | at the identity provider | `AppEntity` |
| Protocol code | none | OpenIddict |

## The implemented flow

```mermaid
sequenceDiagram
    participant P as Projektradar :9999
    participant S as Agile360
    participant L as Login method
    P-->>S: 1. 302 → /api/connect/authorize<br/>client_id, redirect_uri, state, PKCE
    Note over S: 2. AuthorizeGet<br/>302 → /appGrants/authorize (SPA)
    S-->>L: 3. /auth/login?back=… (password, or 302 to Entra)
    L-->>S: Signed in
    Note over S: 4. AuthorizePage<br/>authorizeInfo, save Grant
    S-->>P: 5. POST /api/connect/authorize<br/>→ 302 /callback?code&state
    P->>S: 6. POST /api/connect/token<br/>code, code_verifier, client_id
    Note over S: 7. Token(): single-use code,<br/>AuthTokenServer.CreateToken(user, grant)
    S->>P: 8. access_token = Signum token<br/>refresh_token, expires_in
    P->>S: 9. Bearer → /api/query/… (New_Token kept, later refresh_token)
```

| Step | Code |
|---|---|
| 1, 5 | OpenIddict validates the request; `AppGrantsServer.ValidateAuthorizationRequest`: active App, registered redirect URL |
| 2, 5 | `AppGrantsController.AuthorizeGet` / `AuthorizePost` (user's Signum token, Grant, decision) |
| 4 | `AuthorizePage.tsx`, the Grant view (`Templates/Grant.tsx` + the Host's mixins) |
| 6 | OpenIddict checks PKCE, redirect URL and client; `ValidateTokenRequest`: client type and secret |
| 7 | `AppGrantsController.Token`, `AppGrantsLogic.MarkCodeAsUsed`, `AppGrantsLogic.ApplyDelegation` |
| 8 | `AppGrantsServer.ApplyTokenResponse` puts the Signum token in the response |
| 9 | `AuthTokenServer.ValidateDelegatedRequest`: Grant still active, not a denied endpoint (`AppGrantsServer.DeniedActions`: setting the password) |

- **Change access:** the App sends `prompt=consent`, and the consent page shows the existing Grant to edit instead of continuing silently.
- **Disconnect:** the App revokes its refresh token at `POST /api/connect/revoke` (RFC 7009); `AppGrantsServer.HandleRevocationRequest` revokes the Grant, so the next connection asks for consent again.

## Setup

- `AppGrantsLogic.Start(sb, (grant, app) => new MyGrantInfo(grant, app))` and `AppGrantsLogic.RegisterUserTypeCondition(sb, condition)`.
- `services.AddAppGrantsAuthorizationServer(authTokenEncryptionKey, allowHttp: !production)` and `app.UseAuthentication()` after `UseRouting()`.
- `MixinDeclarations.Register<OperationLogEntity, GrantMixin>()` to record the Grant of each operation.
- `AppGrantsClient.start({ routes })` in the client.

See `Agile360/AppGrants` for a Host (role and domains through mixins) and `Samples/Projektradar` for an App.
