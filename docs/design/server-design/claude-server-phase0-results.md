# Cairn Server: results of phase 0

Written by Claude on 2026-12-28. Phase 0 of the [plan](claude-server-plan-1.md) tried the riskiest ideas with throwaway programs. Only the findings are kept.

| Step | Result |
|---|---|
| 0.1 .NET 10 beside .NET 9 | Done. All existing checks pass |
| 0.2 Sign-in through the server | Works with Authelia and Keycloak. "Use another account" needed another way |
| 0.3 CairnSync beside Playback | Works on v0.111.1 and v0.115.0 |

## 0.1 .NET 10 beside .NET 9

- SDK 10.0.405 is installed beside 9.0.321. `global.json` pins .NET 9 for the repository, `server/global.json` .NET 10 for the server.
- Worktrees under `.claude/worktrees` follow the pin of the main checkout, even if their branch doesn't have the file.
- **Without a pin, `dotnet` now takes version 10.** `sts2-envs` is a repository of its own and has none. Its scripts build the mods with the folder they are called from as the current one, so those builds use .NET 10 until it gets a pin too. Both mods build that way without errors or warnings, but no game test used such a build.

- With the pins, the checks of every folder pass (`check-touched.ps1 -All`), built with .NET 9 as before.

## 0.2 Sign-in through the server

A small ASP.NET Core server on .NET 10 with the two pages of design 6.1, and a scripted browser as the user. Real Authelia 4.39.28 and Keycloak 26.8.4 ran on GitHub Actions, over HTTPS and behind a proxy (Caddy), with made-up users.
**The same program works with both, by settings alone.** All 16 checks pass with each ([run](https://github.com/jacobmetrick/cairn/actions/runs/52441149167)):

- Opening the link approves nothing, and neither does a request without the page's own secret.
- The token comes once. Groups arrive, and only the user in the admin group is an admin.
- "Use another account" gives the other user, after the change below.
- A second profile needs only a click, no new login. Cancel, wrong codes and missing tokens are refused.

**The design's "Use another account" did not work.** It sent the user back with `prompt=login`. Both providers then ask the *same* user to log in again, with no way to be someone else. What works is signing out at the provider first:

| Provider | How |
|---|---|
| Announces a sign-out address (`end_session_endpoint`), like Keycloak | The standard sign-out. The host enters `https://<server>/signout-callback-oidc` there |
| Doesn't, like Authelia | A setting with the provider's logout page: `https://auth.example.com/logout?rd={return}` |
| Neither | `prompt=login`, with a hint to sign out at the provider first |

This also signs the user out of other sites that use the same provider, so the page should say so.

**For the implementation:**

- Groups need `ClaimActions.MapJsonKey`. Without a mapping, ASP.NET Core drops what comes from the user info address. Keycloak sends groups in two places, so remove doubles.
- The standard sign-out needs the ID token, so `SaveTokens` must be on.
- Authelia's entry for Cairn needs `token_endpoint_auth_method: client_secret_post`, as ASP.NET Core sends the secret in the request body. The test also used `consent_mode: implicit`, as Cairn's own page asks already.
- Keycloak has no permission called `groups` unless the host makes one. There, Cairn asks for `openid profile` only, and a "group membership" mapper adds the claim.
- The OpenID Connect package brings in `Microsoft.Bcl.Cryptography` 10.0.2, which has a [known vulnerability](https://github.com/advisories/GHSA-jhxf-6qff-p2jg). Phase 1 must use a fixed version.

**Not tried:** LLDAP behind Authelia, passkeys, and a proxy other than Caddy.

## 0.3 CairnSync beside Playback

A bare CairnSync and a trial change to Playback 0.59.5, in test copies of the game with synthetic tapes. Tried on v0.111.1 and v0.115.0, with CairnSync loading before and after Playback.

| Question | Answer |
|---|---|
| Can Playback read CairnSync's folder? | Yes, in all four cases |
| Does each profile see only its own user's tapes? | Yes. A profile that isn't connected sees none |
| Is switching profiles in the menu noticed? | Yes, at once: the game has an event for it, and Playback reads the list again whenever Run History opens |
| Can the mod call the server? | HTTPS to a public site, JSON calls and an 8 MiB upload work |
| Can the mod open the browser? | **Only from v0.115 on** |

**The browser needs another way on older games.** `ModHelper.OpenLink` doesn't exist in v0.111 to v0.114, which the mods still support, and mods may not start programs themselves. There, the mod shows the server's address and the short code for the player to type in. So the address must be short:
`https://<server>/connect`, with a field for the code. A copy button would help.

A mod that calls `OpenLink` directly fails to load on those versions, so the call goes behind the same check as other differences between game versions.

**Not tried:** clicking the game's own profile button (the test called the same functions), a real run, a server with a home certificate, and Workshop review.
