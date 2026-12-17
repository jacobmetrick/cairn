# server/

Cloudflare Workers bug report server (Phase 2 of `docs/design/reports-and-sharing.md`), built in TypeScript with Cloudflare `cf` CLI, D1 (SQLite), R2 (private tape bucket), Turnstile, and Cloudflare Access.

## Layout

- `cloudflare.config.ts`: Typed Worker config (D1, R2, Cron Trigger, observability, limits, secret bindings).
- `migrations/0001_initial.sql`: D1 schema for reports, ephemeral daily rate limits, and intake kill switches (ready for Phases 2–5).
- `src/`:
  - `index.ts`: Hostname router (`PUBLIC_HOST`, `ADMIN_HOST`, `DOWNLOAD_HOST`), report intake (`POST /api/reports`), private status/delete (`/r`, `/r/delete`), and daily retention `scheduled` handler.
  - `security.ts`: Web Crypto token/HMAC/timing-safe helpers, untrusted text/bidi sanitization, HTML escaping, strict CSP headers, and zero-unpack `CAIRN` lead validation (`format/spec.md` §2.1).
  - `turnstile.ts`: Canonical server-side Turnstile Siteverify (fails closed; checks `success`, `action`, and `hostname`).
  - `db.ts`: Parameterized D1 queries, rate-limit accounting, replay queue claims, and 90-day/365-day retention cleanup.
  - `pages.ts`: Server-rendered plain-text/HTML public form, private status/delete page, and privacy page.
  - `admin.ts`: Admin triage UI (list, filter, update, merge, queue replay, delete, kill switches) + Cloudflare Access verification.
  - `downloads.ts`: Isolated `DOWNLOAD_HOST` handler serving R2 objects only via signed expiring URLs as attachments (`default-src 'none'; sandbox`).
  - `worker-api.ts`: Phase 4 `solomon` sealed VM endpoints (`POST /api/worker/claim`, `POST /api/worker/results/:id`).
- `test/`: Unit (`security.test.ts`) and Workers-runtime integration (`server.test.ts`) tests via `@cloudflare/vitest-plugin`.

## Local development

Requires Node.js 22+ and `npm install` inside `server/`.

```powershell
cd server
Copy-Item .dev.vars.example .dev.vars   # local-only dev secrets (git-ignored)
npx cf d1 migrations apply cairn-reports-db --local
npm run dev
```

In local dev (`LOCAL_DEV=true`):

- Public form & privacy page: `http://localhost:5173/` and `http://localhost:5173/privacy`
- Admin UI: `http://localhost:5173/_admin` (in production, strictly isolated to `ADMIN_HOST` behind Cloudflare Access)
- Signed downloads: `http://localhost:5173/_dl/tape/...` (in production, strictly isolated to `DOWNLOAD_HOST`)

## T0

`server\t0.ps1`: runs `npm run check` (`cf workers types && vp check` — typegen, format, lint, typecheck) and `npm test -- --run` (unit + real `workerd`/D1/R2 integration suite via `@cloudflare/vitest-plugin`).
