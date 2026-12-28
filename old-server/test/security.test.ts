import { describe, expect, it } from "vite-plus/test";
import {
	escapeHtml,
	generatePrivateToken,
	hashIpForDay,
	sanitizeText,
	signDownloadToken,
	validateTapeLead,
	verifyDownloadToken,
} from "../src/security.ts";
import { verifyTurnstileToken } from "../src/turnstile.ts";

function makeLead(flags: number, extraBytes = 16): Uint8Array {
	const buf = new Uint8Array(8 + extraBytes);
	buf[0] = 0x43; // C
	buf[1] = 0x41; // A
	buf[2] = 0x49; // I
	buf[3] = 0x52; // R
	buf[4] = 0x4e; // N
	buf[5] = 0; // major
	buf[6] = 1; // minor
	buf[7] = flags;
	return buf;
}

describe("tape and tail container validation (no unpacking)", () => {
	it("accepts valid .cairn tape (flag bit 0 = 0) and .tail sidecar (flag bit 0 = 1)", () => {
		expect(validateTapeLead(makeLead(0), "cairn", 1_048_576)).toEqual({ ok: true, size: 24 });
		expect(validateTapeLead(makeLead(1), "tail", 1_048_576)).toEqual({ ok: true, size: 24 });
	});

	it("rejects wrong magic, truncated files, wrong kind, and oversized files", () => {
		const badMagic = new TextEncoder().encode("NOTCAIRN12345");
		expect(validateTapeLead(badMagic, "cairn", 1_048_576).ok).toBe(false);

		const tooShort = new TextEncoder().encode("CAIRN");
		expect(validateTapeLead(tooShort, "cairn", 1_048_576).ok).toBe(false);

		// Tail uploaded in tape slot or vice versa
		expect(validateTapeLead(makeLead(1), "cairn", 1_048_576)).toMatchObject({
			ok: false,
			code: "wrong_file_kind",
		});
		expect(validateTapeLead(makeLead(0), "tail", 1_048_576)).toMatchObject({
			ok: false,
			code: "wrong_file_kind",
		});

		// Over 1 MiB cap
		const over = makeLead(0, 1_048_576);
		expect(validateTapeLead(over, "cairn", 1_048_576)).toMatchObject({
			ok: false,
			code: "file_too_large",
		});
	});
});

describe("text hygiene and crypto primitives", () => {
	it("strips control characters and Unicode bidi overrides", () => {
		const dirty = "hello\x00\x07\u202Eworld\u2066\r\nline2\u200F";
		expect(sanitizeText(dirty, 100, { allowNewlines: true })).toBe("helloworld\nline2");
		expect(sanitizeText(dirty, 100, { allowNewlines: false })).toBe("helloworld line2");
		expect(sanitizeText("abcdef", 4)).toBe("abcd");
	});

	it("escapes HTML special characters", () => {
		expect(escapeHtml(`<script>alert("x"&'y')</script>`)).toBe(
			"&lt;script&gt;alert(&quot;x&quot;&amp;&#39;y&#39;)&lt;/script&gt;",
		);
	});

	it("generates >= 128-bit unique base64url private tokens", () => {
		const t1 = generatePrivateToken();
		const t2 = generatePrivateToken();
		expect(t1.length).toBeGreaterThanOrEqual(22); // 160 bits = 27 chars
		expect(t1).not.toBe(t2);
		expect(/^[A-Za-z0-9_-]+$/.test(t1)).toBe(true);
	});

	it("rotates IP hashes per UTC day", async () => {
		const h1 = await hashIpForDay("secret", "2026-12-17", "203.0.113.9");
		const h2 = await hashIpForDay("secret", "2026-12-18", "203.0.113.9");
		expect(h1).not.toBe(h2);
		expect(h1).not.toContain("203.0.113.9");
	});

	it("signs and verifies expiring download tokens", async () => {
		const secret = "download-secret";
		const sig = await signDownloadToken(secret, 42, "cairn", 2000);
		expect(await verifyDownloadToken(secret, 42, "cairn", 2000, sig, 1500)).toBe(true);
		expect(await verifyDownloadToken(secret, 42, "cairn", 2000, sig, 2000)).toBe(false); // expired
		expect(await verifyDownloadToken(secret, 43, "cairn", 2000, sig, 1500)).toBe(false); // wrong id
		expect(await verifyDownloadToken(secret, 42, "tail", 2000, sig, 1500)).toBe(false); // wrong kind
		expect(await verifyDownloadToken(secret, 42, "cairn", 2000, "0".repeat(64), 1500)).toBe(false);
	});
});

describe("Turnstile verification", () => {
	it("accepts valid token with matching action and hostname, and fails closed otherwise", async () => {
		const okFetch: typeof fetch = async () =>
			new Response(
				JSON.stringify({ success: true, action: "report", hostname: "reports.cairnsts.example" }),
				{ status: 200, headers: { "Content-Type": "application/json" } },
			);

		const resOk = await verifyTurnstileToken({
			token: "valid-token",
			secret: "ts-secret",
			clientIp: "198.51.100.1",
			expectedHostnames: new Set(["reports.cairnsts.example"]),
			fetchImpl: okFetch,
		});
		expect(resOk.ok).toBe(true);

		// Wrong hostname rejected
		const resBadHost = await verifyTurnstileToken({
			token: "valid-token",
			secret: "ts-secret",
			clientIp: "198.51.100.1",
			expectedHostnames: new Set(["other.example"]),
			fetchImpl: okFetch,
		});
		expect(resBadHost).toEqual({ ok: false, reason: "siteverify_hostname_mismatch" });

		// Action mismatch rejected
		const wrongActionFetch: typeof fetch = async () =>
			new Response(
				JSON.stringify({ success: true, action: "login", hostname: "reports.cairnsts.example" }),
				{ status: 200, headers: { "Content-Type": "application/json" } },
			);
		const resBadAction = await verifyTurnstileToken({
			token: "valid-token",
			secret: "ts-secret",
			clientIp: "198.51.100.1",
			expectedHostnames: new Set(["reports.cairnsts.example"]),
			fetchImpl: wrongActionFetch,
		});
		expect(resBadAction).toEqual({ ok: false, reason: "siteverify_action_mismatch" });

		// Network error fails closed
		const failingFetch: typeof fetch = async () => {
			throw new Error("network down");
		};
		const resNetErr = await verifyTurnstileToken({
			token: "valid-token",
			secret: "ts-secret",
			clientIp: "198.51.100.1",
			expectedHostnames: new Set(["reports.cairnsts.example"]),
			fetchImpl: failingFetch,
		});
		expect(resNetErr).toEqual({ ok: false, reason: "siteverify_network_error" });
	});
});
