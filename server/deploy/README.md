# Hosting a Cairn Server

A Cairn Server keeps the tapes and run files of a few people, and syncs them between their computers. Players use it with the mod [Cairn Sync](https://steamcommunity.com/sharedfiles/filedetails/?id=3866212214). What changed in each version: [CHANGELOG.md](https://github.com/jacobmetrick/cairn/blob/main/server/CHANGELOG.md).

This folder has an example with everything: the server, its database, [Authelia](https://www.authelia.com/) for signing in, and [Caddy](https://caddyserver.com/) for HTTPS.

## What you need

- A computer that is always on, with Docker and its Compose plugin, `openssl` and `bash`. A small one will do, also one with an ARM processor (64-bit).
- Two names below one domain, such as `cairn.my.org` and `auth.my.org`, that lead to it. Signing in needs HTTPS, so IP addresses and `localhost` won't do, not even at home.

## Setting it up

1. Get the setup files, this folder:

   ```bash
   curl -fL https://github.com/jacobmetrick/cairn/releases/download/server-v1.2.0/cairn-server-setup.tar.gz | tar -xz
   cd cairn-server
   ```

2. Copy the settings and put in your two names:

   ```bash
   cp .env.example .env
   nano .env
   ```

3. Make the passwords and Authelia's settings. It asks for your own user name and password, and makes you the admin:

   ```bash
   ./setup.sh
   ```

4. Start everything. This downloads the server too:

   ```bash
   docker compose up -d --wait
   ```

5. On your PC, get `cairn-cli`, the command-line tool (below), and sign in. A browser opens and asks whether to connect it:

   ```bash
   cairn-cli login cairn.my.org
   ```

   You don't need it to play: Cairn Sync connects by itself, from its settings on the game's Mods screen.

**Keep `.env` and `authelia/` to yourself.** They hold all the passwords.

## Getting cairn-cli

Download the file for your computer and unpack it. It needs nothing else installed. The program in the folder is `cairn-cli`; run it in a terminal, from that folder or from wherever you put it.

| Computer | Download |
|---|---|
| Windows | [cairn-cli-win-x64.zip](https://github.com/jacobmetrick/cairn/releases/download/server-v1.2.0/cairn-cli-win-x64.zip) |
| Linux | [cairn-cli-linux-x64.tar.gz](https://github.com/jacobmetrick/cairn/releases/download/server-v1.2.0/cairn-cli-linux-x64.tar.gz), or [for ARM](https://github.com/jacobmetrick/cairn/releases/download/server-v1.2.0/cairn-cli-linux-arm64.tar.gz) |
| Mac | [cairn-cli-osx-arm64.tar.gz](https://github.com/jacobmetrick/cairn/releases/download/server-v1.2.0/cairn-cli-osx-arm64.tar.gz), or [for one with an Intel processor](https://github.com/jacobmetrick/cairn/releases/download/server-v1.2.0/cairn-cli-osx-x64.tar.gz) |

The files aren't signed, so Windows and macOS may warn you the first time. On Windows, choose "More info", then "Run anyway". On a Mac, allow it once, in its folder:

```bash
xattr -d com.apple.quarantine cairn-cli
```

It imports and exports runs, and it searches and counts them: `cairn-cli list result:win card:bash` finds runs, `cairn-cli stats` shows your win rates. `cairn-cli help` has everything it can do.

To check a download, compare its SHA-256 with `SHA256SUMS` on the [release's page](https://github.com/jacobmetrick/cairn/releases/tag/server-v1.2.0).

## Building it yourself

With the repository, Docker's Buildx plugin and the [.NET 10 SDK](https://dotnet.microsoft.com/download), from the repository's main folder:

```bash
docker build -f server/Dockerfile -t cairn-server .
cd server && dotnet publish src/Cairn.Cli -c Release -o cairn-cli
```

Then put `CAIRN_IMAGE=cairn-server` into `.env`, and find the tool in `server/cairn-cli`.

## Certificates

- **Both names can be reached from the internet, on ports 80 and 443:** Caddy gets certificates by itself.
- **Only at home:** the names must still be real ones, but may lead to a home address. Caddy then needs a [DNS challenge](https://caddyserver.com/docs/automatic-https#dns-challenge), for which it needs the plugin of your DNS provider.
- A certificate you made yourself works only if every computer that uses the server trusts it, and the server's container too.

## You have some of this already

| You have | Then |
|---|---|
| **A proxy** | Take out `caddy` and give `cairn` a port only your proxy can reach, such as `ports: ["127.0.0.1:8080:8080"]`. The proxy handles HTTPS, passes on `X-Forwarded-For`, and lets through bodies of at least 8 MB. It must not limit how long a whole answer may take (in Caddy: `write` under `timeouts`), or big exports are cut off; a limit on stalled ones is fine (`write_idle`). The server trusts loopback proxies by default (and `compose.yml` adds Docker's private networks); if your proxy reaches the server from another address, add its network to `Cairn__TrustedProxies__0` |
| **A database** | Take out `postgres` and put your connection string into `Cairn__Database`. It must be Postgres 15 or newer |
| **Authelia** | Take out `authelia`, add Cairn's client from `setup.sh` to your configuration, and put its secret into `.env`. With LLDAP behind it, make a group `cairn-admins` there |
| **Another provider** | Any that speaks OpenID Connect. See the next table |

Settings for the sign-in provider. In the compose file each one starts with `Cairn__SignIn__`:

| Setting | Meaning |
|---|---|
| `Provider`, `ClientId`, `ClientSecret` | Its address, and what it calls this server. Tell it to send people back to `https://YOUR-SERVER/signin-oidc`, and after signing out to `https://YOUR-SERVER/signout-callback-oidc` |
| `Scopes` | What to ask it for: `openid profile groups`. Keycloak needs `openid profile` and a mapper that adds the groups |
| `AdminClaim`, `AdminValue` | Who is an admin: whoever's `groups` has `cairn-admins` |
| `UserClaim`, `UserValue` | Who may use the server. Without a value, everyone the provider lets in |
| `LogoutUrl` | Only if the provider announces no sign-out address, like Authelia |

## Looking after it

**Users:** for another one, add them to `authelia/users.yml`. To keep somebody out, take them out there **and** run `cairn-cli admin block NAME`: computers that are connected already don't ask Authelia again. As an admin, sign in with `cairn-cli login --admin`, which lasts a day, then see `cairn-cli admin help`.

**Public links:** with `cairn-cli share RUN`, a user makes an address for one tape. Anybody who has it can open it in Cairn Playback ("Open from link…" in Run History), without signing in, if your server can be reached from the internet. `cairn-cli links` lists them and `cairn-cli unshare` withdraws one, at once. A run file can't be shared, as it holds Steam IDs. Don't want this on your server? Set `CAIRN_PUBLIC_LINKS=false` in `.env`: existing links stop too. If your proxy puts its own sign-in in front of Cairn, leave out `/s/`, or links won't open.

**Backups:** run this every day, for example with a timer, and copy the result to another computer:

```bash
./backup.sh
```

It works while the server runs. It leaves out `.env` and `authelia/`, so keep copies of those too, somewhere safe.

**Restoring** works only into an empty setup, so that it can't overwrite anything:

```bash
./restore.sh backups/2027-01-31T120000Z
```

Afterwards everybody has to sign in again, as the backup could hold tokens that were ended since, of a stolen computer for example. Public links all end for the same reason. Two things come back with an old backup: runs that players deleted for good since then, and users you blocked since then. **Block those again.**

**Updates:** make a backup, then get the newest version 1 and start it:

```bash
./backup.sh
docker compose pull
docker compose up -d --wait
```

If you use `cairn-cli`, download the new one too. The server changes its database by itself. It can't go back to an older version afterwards, except with the backup. If the setup files change too, the [changelog](https://github.com/jacobmetrick/cairn/blob/main/server/CHANGELOG.md) says what to do.

**Something is wrong?** `docker compose logs cairn` never holds tokens, names of players or Steam IDs, so you can show it to others.

## Good to know

- **Whoever runs the server can read everything on its disk,** whatever the server itself allows. Tell your friends.
- Run files of co-op runs hold the Steam IDs of everybody who played. The server never shows them to other users.
- **Is your server open to everybody your provider lets in?** Then set `UserValue`. Every user may store 5 GB, and can see the names of others who uploaded the same co-op run.
- With visitors over IPv6, Docker may show the server one address for all of them, and they share the limits for signing in. Turning on IPv6 for the network `web` fixes that.
- The server's container has no rights beyond its own folder, and nothing but the server reaches the database.
