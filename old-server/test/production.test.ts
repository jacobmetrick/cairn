// Production-mode checks: the server fails closed when a required setting is missing, the admin
// host never trusts Cf-Access-* headers without a verified token, and stray host names get nothing.
import { env } from "cloudflare:workers";
import { describe, expect, it } from "vite-plus/test";
import worker from "../src/index.ts";

const PUBLIC = "reports.test.example";
const ADMIN = "admin.test.example";
const DL = "dl.test.example";

function prodEnv(overrides: Partial<Record<keyof Env, string>> = {}): Env {
	return {
		...env,
		LOCAL_DEV: "false",
		REQUIRE_TURNSTILE: "false",
		PUBLIC_HOST: PUBLIC,
		ADMIN_HOST: ADMIN,
		DOWNLOAD_HOST: DL,
		ACCESS_TEAM_DOMAIN: "team.cloudflareaccess.example",
		ACCESS_AUD: "test-aud",
		PRIVACY_CONTACT: "reports-contact@test.example",
		...overrides,
	} as Env;
}

describe("production mode", () => {
	it("refuses every request while a required setting is missing", async () => {
		for (const missing of [
			"IP_HASH_SECRET",
			"DOWNLOAD_SIGNING_SECRET",
			"ACCESS_TEAM_DOMAIN",
			"ACCESS_AUD",
			"PRIVACY_CONTACT",
		] as const) {
			const e = prodEnv({ [missing]: "" });
			for (const host of [PUBLIC, ADMIN, DL]) {
				const resp = await worker.fetch(new Request(`https://${host}/`), e);
				expect(resp.status, `${missing} on ${host}`).toBe(503);
			}
		}
		const withTurnstile = prodEnv({ REQUIRE_TURNSTILE: "true", TURNSTILE_SECRET: "" });
		expect((await worker.fetch(new Request(`https://${PUBLIC}/`), withTurnstile)).status).toBe(503);
	});

	it("serves the privacy page, with the contact, when configured", async () => {
		const e = prodEnv();
		const privacy = await worker.fetch(new Request(`https://${PUBLIC}/privacy`), e);
		expect(privacy.status).toBe(200);
		expect(await privacy.text()).toContain("reports-contact@test.example");
	});

	it("never lets Cf-Access-* headers alone into the admin host", async () => {
		const e = prodEnv();
		const forged = {
			"Cf-Access-Authenticated-User-Email": "attacker@test.example",
			"Cf-Access-Jwt-Assertion": "not.a.jwt",
		};
		const resp = await worker.fetch(new Request(`https://${ADMIN}/`, { headers: forged }), e);
		expect(resp.status).toBe(401);
		const bare = await worker.fetch(new Request(`https://${ADMIN}/`), e);
		expect(bare.status).toBe(401);
	});

	it("serves nothing on host names other than our three", async () => {
		const e = prodEnv();
		for (const host of [
			"cairn-reports.someone.workers.dev",
			"abc123-cairn-reports.someone.workers.dev",
		]) {
			for (const path of ["/", "/privacy", "/r?t=xxxxxxxxxxxxxxxxxxxx", "/health"]) {
				const resp = await worker.fetch(new Request(`https://${host}${path}`), e);
				expect(resp.status, `${host}${path}`).toBe(404);
			}
		}
	});
});
