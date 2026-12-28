import { env, exports } from "cloudflare:workers";
import { beforeEach, describe, expect, it } from "vite-plus/test";
import schemaSql from "../migrations/0001_initial.sql?raw";
import { runRetentionCleanup } from "../src/db.ts";
import { parseConfig } from "../src/types.ts";

function makeCairnBytes(flags = 0, payload = "test-payload"): Uint8Array {
	const enc = new TextEncoder().encode(payload);
	const out = new Uint8Array(8 + enc.length);
	out[0] = 0x43;
	out[1] = 0x41;
	out[2] = 0x49;
	out[3] = 0x52;
	out[4] = 0x4e;
	out[5] = 0;
	out[6] = 1;
	out[7] = flags;
	out.set(enc, 8);
	return out;
}

async function resetDb(): Promise<void> {
	// Drop tables cleanly between tests and re-apply the real migration SQL
	await env.DB.batch([
		env.DB.prepare("DROP TABLE IF EXISTS reports"),
		env.DB.prepare("DROP TABLE IF EXISTS rate_limits"),
		env.DB.prepare("DROP TABLE IF EXISTS settings"),
	]);
	const statements = schemaSql
		.replace(/--[^\n]*/g, "")
		.split(";")
		.map((s) => s.trim())
		.filter((s) => s.length > 0);
	for (const stmt of statements) {
		await env.DB.prepare(stmt).run();
	}
}

beforeEach(async () => {
	await resetDb();
});

describe("public pages and headers", () => {
	it("serves web form, privacy page, and health check with strict security headers", async () => {
		const formResp = await exports.default.fetch("http://localhost/");
		expect(formResp.status).toBe(200);
		expect(formResp.headers.get("Referrer-Policy")).toBe("no-referrer");
		expect(formResp.headers.get("X-Content-Type-Options")).toBe("nosniff");
		expect(formResp.headers.get("X-Frame-Options")).toBe("DENY");
		expect(formResp.headers.get("Content-Security-Policy")).toContain("frame-ancestors 'none'");
		const formHtml = await formResp.text();
		expect(formHtml).toContain("not affiliated with or endorsed by Mega Crit");
		expect(formHtml).toContain("You may keep this tape");

		const privacyResp = await exports.default.fetch("http://localhost/privacy");
		expect(privacyResp.status).toBe(200);
		expect(await privacyResp.text()).toContain("deleted automatically 90 days after closing");

		const healthResp = await exports.default.fetch("http://localhost/health");
		expect(healthResp.status).toBe(200);
		expect(await healthResp.json()).toEqual({ ok: true });
	});
});

describe("report submission, private link, XSS safety, and immediate deletion", () => {
	it("submits web report with .cairn + .tail, escapes untrusted text, and deletes immediately via POST", async () => {
		const cairnBytes = makeCairnBytes(0, "main-tape-bytes");
		const tailBytes = makeCairnBytes(1, "tail-sidecar-bytes");

		const form = new FormData();
		form.set("source", "web");
		form.set("description", "Desync on floor 12 <script>alert(1)</script>\u202E");
		form.set("contact", "player@example.com <b>bold</b>");
		form.set("game_version", "0.115.0");
		form.set("keep_for_testing", "1");
		form.set("tape", new File([cairnBytes], "run.cairn", { type: "application/octet-stream" }));
		form.set("tail", new File([tailBytes], "run.cairn.tail", { type: "application/octet-stream" }));

		const submitResp = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			redirect: "manual",
			headers: { "CF-Connecting-IP": "198.51.100.10" },
			body: form,
		});
		expect(submitResp.status).toBe(303);
		const location = submitResp.headers.get("Location");
		expect(location).toBeTruthy();
		expect(location).toMatch(/^\/r\?t=[A-Za-z0-9_-]+&sent=1$/);

		const statusUrl = new URL(location!, "http://localhost");
		const token = statusUrl.searchParams.get("t")!;

		// Private token is NEVER stored raw in D1
		const row = await env.DB.prepare("SELECT * FROM reports WHERE id = 1").first<{
			token_hash: string;
			tape_r2_key: string;
			tail_r2_key: string;
			description: string;
		}>();
		expect(row).not.toBeNull();
		expect(row!.token_hash).not.toBe(token);
		expect(row!.token_hash.length).toBe(64);
		expect(row!.tape_r2_key).toMatch(/^reports\/[0-9a-f-]+\.cairn$/);
		expect(row!.tail_r2_key).toMatch(/^reports\/[0-9a-f-]+\.tail$/);
		expect(row!.description).not.toContain("\u202E");

		// R2 objects exist
		expect(await env.TAPES.get(row!.tape_r2_key)).not.toBeNull();
		expect(await env.TAPES.get(row!.tail_r2_key)).not.toBeNull();

		// Private status page shows report and never executes HTML
		const statusResp = await exports.default.fetch(statusUrl.toString());
		expect(statusResp.status).toBe(200);
		expect(statusResp.headers.get("Referrer-Policy")).toBe("no-referrer");
		const statusHtml = await statusResp.text();
		expect(statusHtml).toContain("Report #1");
		expect(statusHtml).toContain("Yes (opted in)");

		// Admin detail page escapes XSS in description and contact
		const adminResp = await exports.default.fetch("http://localhost/_admin/reports/1");
		expect(adminResp.status).toBe(200);
		const adminHtml = await adminResp.text();
		expect(adminHtml).toContain("&lt;script&gt;alert(1)&lt;/script&gt;");
		expect(adminHtml).not.toContain("<script>alert(1)</script>");
		expect(adminHtml).toContain("&lt;b&gt;bold&lt;/b&gt;");

		// Delete without confirm checkbox fails with 400
		const badDelForm = new FormData();
		badDelForm.set("token", token);
		const badDelResp = await exports.default.fetch("http://localhost/r/delete", {
			method: "POST",
			body: badDelForm,
		});
		expect(badDelResp.status).toBe(400);

		// Confirmed POST delete removes D1 row AND both R2 objects immediately
		const delForm = new FormData();
		delForm.set("token", token);
		delForm.set("confirm", "yes");
		const delResp = await exports.default.fetch("http://localhost/r/delete", {
			method: "POST",
			body: delForm,
		});
		expect(delResp.status).toBe(200);
		expect(await delResp.text()).toContain("Report #1 deleted");

		expect(await env.DB.prepare("SELECT id FROM reports WHERE id = 1").first()).toBeNull();
		expect(await env.TAPES.get(row!.tape_r2_key)).toBeNull();
		expect(await env.TAPES.get(row!.tail_r2_key)).toBeNull();

		// Link now returns 404
		const afterDel = await exports.default.fetch(statusUrl.toString());
		expect(afterDel.status).toBe(404);
	});

	it("rejects invalid magic, tail without tape, and oversized uploads without storing blobs", async () => {
		// Bad magic
		const badForm = new FormData();
		badForm.set("description", "broken file");
		badForm.set("tape", new File([new TextEncoder().encode("NOT_A_CAIRN_TAPE")], "fake.cairn"));
		const badResp = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			headers: { Accept: "application/json" },
			body: badForm,
		});
		expect(badResp.status).toBe(400);
		expect(await badResp.json()).toMatchObject({ error: "invalid_magic" });

		// Tail without tape
		const tailOnly = new FormData();
		tailOnly.set("description", "only tail");
		tailOnly.set("tail", new File([makeCairnBytes(1)], "orphan.tail"));
		const tailResp = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			headers: { Accept: "application/json" },
			body: tailOnly,
		});
		expect(tailResp.status).toBe(400);
		expect(await tailResp.json()).toMatchObject({ error: "tail_without_tape" });

		// Over 1 MiB cap
		const bigBuf = new Uint8Array(1_048_577);
		bigBuf.set(makeCairnBytes(0, ""), 0);
		const bigForm = new FormData();
		bigForm.set("description", "too big");
		bigForm.set("tape", new File([bigBuf], "huge.cairn"));
		const bigResp = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			headers: { Accept: "application/json" },
			body: bigForm,
		});
		expect(bigResp.status).toBe(413);
		expect(await bigResp.json()).toMatchObject({ error: "tape_too_large" });
	});
});

describe("in-game intake, rate limits, and kill switches", () => {
	it("accepts in-game JSON/multipart reports and respects independent kill switch", async () => {
		const gameResp = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			headers: {
				"Content-Type": "application/json",
				"CF-Connecting-IP": "198.51.100.20",
			},
			body: JSON.stringify({
				source: "game",
				description: "Playback stuck on card reward",
				game_version: "0.115.0",
				playback_version: "0.46.2",
				replay_outcome: "stuck",
			}),
		});
		expect(gameResp.status).toBe(201);
		const body = (await gameResp.json()) as { id: number; status_url: string; state: string };
		expect(body.id).toBe(1);
		expect(body.state).toBe("new");
		expect(body.status_url).toContain("/r?t=");

		// Disable in-game reports via admin kill switch while leaving web enabled
		const swForm = new FormData();
		swForm.set("web_reports_enabled", "1");
		const swResp = await exports.default.fetch("http://localhost/_admin/settings/switches", {
			method: "POST",
			redirect: "manual",
			body: swForm,
		});
		expect(swResp.status).toBe(303);

		// In-game report now returns 503 with fallback web_url
		const pausedGame = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.21" },
			body: JSON.stringify({ source: "game", description: "Should be paused" }),
		});
		expect(pausedGame.status).toBe(503);
		expect(await pausedGame.json()).toMatchObject({
			error: "game_reports_paused",
			web_url: "http://localhost/",
		});

		// Web report still works
		const webForm = new FormData();
		webForm.set("source", "web");
		webForm.set("description", "Web still open");
		const webResp = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			redirect: "manual",
			headers: { "CF-Connecting-IP": "198.51.100.22" },
			body: webForm,
		});
		expect(webResp.status).toBe(303);
	});

	it("enforces per-IP hourly limit without ever storing raw IP addresses", async () => {
		const ip = "203.0.113.77";
		for (let i = 0; i < 5; i++) {
			const res = await exports.default.fetch("http://localhost/api/reports", {
				method: "POST",
				headers: { "Content-Type": "application/json", "CF-Connecting-IP": ip },
				body: JSON.stringify({ source: "game", description: `report ${i}` }),
			});
			expect(res.status).toBe(201);
		}

		// 6th report from same IP is rate limited
		const sixth = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			headers: { "Content-Type": "application/json", "CF-Connecting-IP": ip },
			body: JSON.stringify({ source: "game", description: "report 6" }),
		});
		expect(sixth.status).toBe(429);

		// Different IP still succeeds
		const otherIp = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.88" },
			body: JSON.stringify({ source: "game", description: "different ip" }),
		});
		expect(otherIp.status).toBe(201);

		// Raw IP never appears in D1 rate_limits
		const buckets = await env.DB.prepare("SELECT bucket FROM rate_limits").all<{
			bucket: string;
		}>();
		expect(buckets.results.length).toBeGreaterThan(0);
		for (const b of buckets.results) {
			expect(b.bucket).not.toContain(ip);
			expect(b.bucket).not.toContain("203.0.113.88");
		}
	});
});

describe("admin triage, merging, isolated signed downloads, and solomon worker API", () => {
	it("updates state, mirrors canonical status on merged duplicates, serves signed downloads, and runs worker API", async () => {
		const tapeBytes = makeCairnBytes(0, "identical-run-bytes");

		// Submit report #1 (canonical)
		const f1 = new FormData();
		f1.set("source", "web");
		f1.set("description", "First report of bug");
		f1.set("contact", "secret-email@example.com");
		f1.set("seed", "ABCD1234EFGH");
		f1.set("tape", new File([tapeBytes], "a.cairn"));
		const r1 = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			redirect: "manual",
			headers: { "CF-Connecting-IP": "198.51.100.30" },
			body: f1,
		});
		expect(r1.status).toBe(303);

		// Submit report #2 (duplicate)
		const f2 = new FormData();
		f2.set("source", "web");
		f2.set("description", "Second report of same bug");
		f2.set("tape", new File([tapeBytes], "b.cairn"));
		const r2 = await exports.default.fetch("http://localhost/api/reports", {
			method: "POST",
			redirect: "manual",
			headers: { "CF-Connecting-IP": "198.51.100.31" },
			body: f2,
		});
		expect(r2.status).toBe(303);
		const r2Location = r2.headers.get("Location")!;

		// Update #1 to Fixed in 0.47.0 with public & internal notes
		const upd1 = new FormData();
		upd1.set("state", "fixed");
		upd1.set("fixed_in_version", "0.47.0");
		upd1.set("public_note", "Fixed in Playback 0.47.0!");
		upd1.set("internal_note", "Internal stack trace secret");
		const upd1Resp = await exports.default.fetch("http://localhost/_admin/reports/1/update", {
			method: "POST",
			redirect: "manual",
			body: upd1,
		});
		expect(upd1Resp.status).toBe(303);

		// Merge #2 into #1
		const upd2 = new FormData();
		upd2.set("state", "closed_duplicate");
		upd2.set("duplicate_of_id", "1");
		const upd2Resp = await exports.default.fetch("http://localhost/_admin/reports/2/update", {
			method: "POST",
			redirect: "manual",
			body: upd2,
		});
		expect(upd2Resp.status).toBe(303);

		// Reporter #2's own status page still works and shows canonical Fixed status + public note, NEVER internal note
		const r2Status = await exports.default.fetch(`http://localhost${r2Location}`);
		expect(r2Status.status).toBe(200);
		const r2Html = await r2Status.text();
		expect(r2Html).toContain("Report #2");
		expect(r2Html).toContain("Fixed in version 0.47.0");
		expect(r2Html).toContain("Fixed in Playback 0.47.0!");
		expect(r2Html).not.toContain("Internal stack trace secret");

		// Admin detail shows exact duplicate match and signed download link
		const detailResp = await exports.default.fetch("http://localhost/_admin/reports/1");
		const detailHtml = await detailResp.text();
		expect(detailHtml).toContain("Exact same tape SHA-256");
		expect(detailHtml).toContain("#2");

		const linkMatch = /href="([^"]*\/_dl\/tape\/1\/cairn\?[^"]+)"/.exec(detailHtml);
		expect(linkMatch).not.toBeNull();
		const signedUrl = linkMatch![1].replace(/&amp;/g, "&");

		// Valid signed download returns exact tape bytes with attachment & sandbox headers
		const dlResp = await exports.default.fetch(signedUrl);
		expect(dlResp.status).toBe(200);
		expect(dlResp.headers.get("Content-Type")).toBe("application/octet-stream");
		expect(dlResp.headers.get("Content-Disposition")).toBe('attachment; filename="report-1.cairn"');
		expect(dlResp.headers.get("Content-Security-Policy")).toBe("default-src 'none'; sandbox");
		expect(new Uint8Array(await dlResp.arrayBuffer())).toEqual(tapeBytes);

		// Tampered signature rejected
		const tamperedResp = await exports.default.fetch(`${signedUrl.slice(0, -4)}0000`);
		expect(tamperedResp.status).toBe(403);

		// Isolated DOWNLOAD_HOST never serves HTML
		const dlHostRoot = await exports.default.fetch("https://dl.cairnsts.example/");
		expect(dlHostRoot.status).toBe(404);

		// Phase 4 solomon worker API: rejects bad key, claims job without exposing text/contact, posts result
		const unauthClaim = await exports.default.fetch("http://localhost/api/worker/claim", {
			method: "POST",
		});
		expect(unauthClaim.status).toBe(401);

		const claimResp = await exports.default.fetch("http://localhost/api/worker/claim", {
			method: "POST",
			headers: { Authorization: `Bearer ${env.WORKER_API_KEY}` },
		});
		expect(claimResp.status).toBe(200);
		const claimText = await claimResp.text();
		expect(claimText).not.toContain("secret-email@example.com");
		expect(claimText).not.toContain("First report of bug");
		const job = JSON.parse(claimText) as { report_id: number; download_urls: { cairn: string } };
		expect(job.report_id).toBe(1);
		expect(job.download_urls.cairn).toContain("/tape/1/cairn?");

		const postResult = await exports.default.fetch("http://localhost/api/worker/results/1", {
			method: "POST",
			headers: {
				Authorization: `Bearer ${env.WORKER_API_KEY}`,
				"Content-Type": "application/json",
			},
			body: JSON.stringify({
				status: "diverged",
				summary: "Checksum mismatch at record 42 on floor 5",
				cause_key: "play_card:floor5:0.115.0",
				detail: { record: 42, floor: 5 },
			}),
		});
		expect(postResult.status).toBe(200);

		const adminAfterReplay = await exports.default.fetch("http://localhost/_admin/reports/1");
		const afterReplayHtml = await adminAfterReplay.text();
		expect(afterReplayHtml).toContain("diverged");
		expect(afterReplayHtml).toContain("Checksum mismatch at record 42 on floor 5");
	});
});

describe("daily retention cleanup", () => {
	it("deletes reports closed >90d ago, open reports >365d ago, their R2 tapes, and old rate limits", async () => {
		const now = 1_800_000_000;
		const daySec = 86_400;

		await env.TAPES.put("reports/old-closed.cairn", makeCairnBytes(0, "old-closed"));
		await env.TAPES.put("reports/recent-closed.cairn", makeCairnBytes(0, "recent-closed"));
		await env.TAPES.put("reports/ancient-open.cairn", makeCairnBytes(0, "ancient-open"));

		await env.DB.batch([
			// Closed 91 days ago -> MUST DELETE
			env.DB.prepare(
				`INSERT INTO reports (id, token_hash, source, state, description, tape_r2_key, tape_bytes, created_at, updated_at, closed_at)
				VALUES (10, 'h10', 'web', 'fixed', 'old closed', 'reports/old-closed.cairn', 20, ?1, ?1, ?2)`,
			).bind(now - 100 * daySec, now - 91 * daySec),
			// Closed 89 days ago -> KEEP
			env.DB.prepare(
				`INSERT INTO reports (id, token_hash, source, state, description, tape_r2_key, tape_bytes, created_at, updated_at, closed_at)
				VALUES (11, 'h11', 'web', 'fixed', 'recent closed', 'reports/recent-closed.cairn', 20, ?1, ?1, ?2)`,
			).bind(now - 100 * daySec, now - 89 * daySec),
			// Still open, created 366 days ago -> MUST DELETE
			env.DB.prepare(
				`INSERT INTO reports (id, token_hash, source, state, description, tape_r2_key, tape_bytes, created_at, updated_at, closed_at)
				VALUES (12, 'h12', 'web', 'new', 'ancient open', 'reports/ancient-open.cairn', 20, ?1, ?1, NULL)`,
			).bind(now - 366 * daySec),
			// Old rate-limit row (3 days old) -> MUST DELETE
			env.DB.prepare(
				"INSERT INTO rate_limits (bucket, day, count) VALUES ('old', '2026-01-01', 3)",
			),
			// Current rate-limit row -> KEEP
			env.DB.prepare(
				"INSERT INTO rate_limits (bucket, day, count) VALUES ('cur', '2027-01-15', 1)",
			),
		]);

		const summary = await runRetentionCleanup(env.DB, env.TAPES, parseConfig(env), now);
		expect(summary.deletedReports).toBe(2);
		expect(summary.deletedR2Objects).toBe(2);
		expect(summary.deletedRateLimitRows).toBe(1);

		expect(await env.DB.prepare("SELECT id FROM reports WHERE id = 10").first()).toBeNull();
		expect(await env.DB.prepare("SELECT id FROM reports WHERE id = 11").first()).not.toBeNull();
		expect(await env.DB.prepare("SELECT id FROM reports WHERE id = 12").first()).toBeNull();

		expect(await env.TAPES.get("reports/old-closed.cairn")).toBeNull();
		expect(await env.TAPES.get("reports/recent-closed.cairn")).not.toBeNull();
		expect(await env.TAPES.get("reports/ancient-open.cairn")).toBeNull();

		expect(
			await env.DB.prepare("SELECT bucket FROM rate_limits WHERE bucket = 'old'").first(),
		).toBeNull();
		expect(
			await env.DB.prepare("SELECT bucket FROM rate_limits WHERE bucket = 'cur'").first(),
		).not.toBeNull();
	});
});
