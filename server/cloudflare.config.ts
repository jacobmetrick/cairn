import { bindings, defineConfig, triggers } from "cf/config";
import * as entrypoint from "./src/index.ts" with { type: "cf-worker" };

const hostEnv: Record<string, string | undefined> =
	(globalThis as { process?: { env?: Record<string, string | undefined> } }).process?.env ?? {};

// Deterministic local-only D1 UUID so `cf dev` and `cf d1 migrations apply --local` share one SQLite file.
const LOCAL_D1_ID = "00000000-0000-4000-8000-000000000001";

export default defineConfig(({ mode }) => {
	const isLocal = mode === "development" || mode === "test";
	const d1Id = hostEnv.CF_D1_ID ?? (isLocal ? LOCAL_D1_ID : undefined);

	return {
		worker: {
			name: "cairn-reports",
			// Serve only on our own host names: no *.workers.dev address and no per-version preview URLs.
			workersDev: false,
			previewUrls: false,
			compatibilityDate: "2026-12-17",
			compatibilityFlags: ["nodejs_compat"],
			entrypoint,
			triggers: [triggers.scheduled({ schedule: "0 4 * * *" })],
			observability: {
				enabled: true,
				redactQueryString: true,
				logs: {
					enabled: true,
					headSamplingRate: 1,
					// Keep automatic invocation URL logs off so private tokens and signed links
					// stay out of edge logs; the Worker emits explicit redacted structured JSON logs.
					invocationLogs: false,
				},
				traces: {
					enabled: true,
					headSamplingRate: 0.05,
				},
			},
			env: {
				DB: bindings.d1({
					name: "cairn-reports-db",
					...(d1Id ? { id: d1Id } : {}),
				}),
				TAPES: bindings.r2({
					name: "cairn-report-tapes",
				}),

				// Hostname routing (separate hosts enforce origin isolation in production)
				PUBLIC_HOST: bindings.text(hostEnv.CAIRN_PUBLIC_HOST ?? "reports.cairnsts.example"),
				ADMIN_HOST: bindings.text(hostEnv.CAIRN_ADMIN_HOST ?? "admin.cairnsts.example"),
				DOWNLOAD_HOST: bindings.text(hostEnv.CAIRN_DOWNLOAD_HOST ?? "dl.cairnsts.example"),

				// How to reach us for deletion requests (shown on the privacy page; required in production)
				PRIVACY_CONTACT: bindings.text(hostEnv.CAIRN_PRIVACY_CONTACT ?? ""),

				// Mode flags
				LOCAL_DEV: bindings.text(isLocal ? "true" : "false"),
				REQUIRE_TURNSTILE: bindings.text(isLocal ? "false" : "true"),
				TURNSTILE_SITE_KEY: bindings.text(hostEnv.CAIRN_TURNSTILE_SITE_KEY ?? ""),

				// Cloudflare Access JWT verification (optional extra defense in depth on ADMIN_HOST)
				ACCESS_TEAM_DOMAIN: bindings.text(hostEnv.CAIRN_ACCESS_TEAM_DOMAIN ?? ""),
				ACCESS_AUD: bindings.text(hostEnv.CAIRN_ACCESS_AUD ?? ""),

				// Size, rate, storage, and retention limits (all configurable without code changes)
				MAX_TAPE_BYTES: bindings.text("1048576"),
				MAX_TAIL_BYTES: bindings.text("1048576"),
				MAX_REPORTS_PER_DAY: bindings.text("500"),
				MAX_GAME_REPORTS_PER_DAY: bindings.text("100"),
				MAX_REPORTS_PER_IP_HOUR: bindings.text("5"),
				MAX_REPORTS_PER_IP_DAY: bindings.text("15"),
				MAX_STORAGE_BYTES: bindings.text("5368709120"),
				RETENTION_CLOSED_DAYS: bindings.text("90"),
				RETENTION_MAX_DAYS: bindings.text("365"),

				// Secrets (set via .dev.vars locally, or `cf workers secrets` / `wrangler secret put` in prod)
				IP_HASH_SECRET: bindings.secret(),
				DOWNLOAD_SIGNING_SECRET: bindings.secret(),
				TURNSTILE_SECRET: bindings.secret(),
				WORKER_API_KEY: bindings.secret(),
			},
		},
	};
});
