const CAIRN_MAGIC = [0x43, 0x41, 0x49, 0x52, 0x4e] as const; // ASCII "CAIRN"
const CAIRN_LEAD_BYTES = 8;

// Strip Unicode bidi/direction override characters (reports-and-sharing.md §6.4)
const BIDI_REGEX = /[\u061C\u200E\u200F\u202A-\u202E\u2066-\u2069]/g;
// Control chars excluding \t (0x09) and \n (0x0A)
// eslint-disable-next-line no-control-regex
const CTRL_NON_WS_REGEX = /[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]/g;

const encoder = new TextEncoder();

export function toHex(bytes: Uint8Array): string {
	let out = "";
	for (const b of bytes) {
		out += b.toString(16).padStart(2, "0");
	}
	return out;
}

export function toBase64Url(bytes: Uint8Array): string {
	let binary = "";
	for (const b of bytes) {
		binary += String.fromCharCode(b);
	}
	return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/g, "");
}

/** Generate a 160-bit (>= 128-bit) unguessable private link token. */
export function generatePrivateToken(): string {
	const bytes = new Uint8Array(20);
	crypto.getRandomValues(bytes);
	return toBase64Url(bytes);
}

export async function sha256Hex(input: string | Uint8Array): Promise<string> {
	const data = typeof input === "string" ? encoder.encode(input) : input;
	const digest = await crypto.subtle.digest("SHA-256", data);
	return toHex(new Uint8Array(digest));
}

/** Constant-time string comparison via SHA-256 + timingSafeEqual (no length leak). */
export async function timingSafeEqualStrings(a: string, b: string): Promise<boolean> {
	const [hashA, hashB] = await Promise.all([
		crypto.subtle.digest("SHA-256", encoder.encode(a)),
		crypto.subtle.digest("SHA-256", encoder.encode(b)),
	]);
	return crypto.subtle.timingSafeEqual(hashA, hashB);
}

async function hmacSha256Hex(secret: string, message: string): Promise<string> {
	const key = await crypto.subtle.importKey(
		"raw",
		encoder.encode(secret),
		{ name: "HMAC", hash: "SHA-256" },
		false,
		["sign"],
	);
	const sig = await crypto.subtle.sign("HMAC", key, encoder.encode(message));
	return toHex(new Uint8Array(sig));
}

/** Daily-rotating scrambled IP hash for rate limits (reports-and-sharing.md §5.3). */
export async function hashIpForDay(secret: string, dayUtc: string, ip: string): Promise<string> {
	return hmacSha256Hex(secret, `ip:${dayUtc}:${ip}`);
}

export type TapeKind = "cairn" | "tail";

/** Create a short-lived HMAC signature for downloading a tape from DOWNLOAD_HOST. */
export async function signDownloadToken(
	secret: string,
	reportId: number,
	kind: TapeKind,
	expiresUnix: number,
): Promise<string> {
	return hmacSha256Hex(secret, `dl:${reportId}:${kind}:${expiresUnix}`);
}

export async function verifyDownloadToken(
	secret: string,
	reportId: number,
	kind: TapeKind,
	expiresUnix: number,
	providedSig: string,
	nowUnix: number,
): Promise<boolean> {
	if (!Number.isFinite(expiresUnix) || expiresUnix <= nowUnix) {
		return false;
	}
	if (!providedSig || providedSig.length !== 64) {
		return false;
	}
	const expected = await signDownloadToken(secret, reportId, kind, expiresUnix);
	return timingSafeEqualStrings(providedSig, expected);
}

/**
 * Sanitize untrusted plain text from strangers (§6.4):
 * removes control characters and Unicode bidi overrides, normalizes line endings, and bounds length.
 */
export function sanitizeText(
	raw: unknown,
	maxLength: number,
	options: { allowNewlines?: boolean } = {},
): string {
	if (typeof raw !== "string") return "";
	const allowNewlines = options.allowNewlines ?? false;
	let s = raw.replace(/\r\n?/g, "\n").replace(BIDI_REGEX, "").replace(CTRL_NON_WS_REGEX, "");
	if (!allowNewlines) {
		s = s.replace(/\s+/g, " ");
	}
	s = s.trim();
	if (s.length > maxLength) {
		s = s.slice(0, maxLength).trimEnd();
	}
	return s;
}

export function sanitizeOptionalText(
	raw: unknown,
	maxLength: number,
	options: { allowNewlines?: boolean } = {},
): string | null {
	const cleaned = sanitizeText(raw, maxLength, options);
	return cleaned.length > 0 ? cleaned : null;
}

export function escapeHtml(text: string): string {
	return text
		.replace(/&/g, "&amp;")
		.replace(/</g, "&lt;")
		.replace(/>/g, "&gt;")
		.replace(/"/g, "&quot;")
		.replace(/'/g, "&#39;");
}

export type TapeValidationResult =
	| { ok: true; size: number }
	| { ok: false; code: string; message: string };

/**
 * Validate a .cairn tape or .cairn.tail sidecar WITHOUT unpacking or parsing it.
 * Checks only size limits and the 8-byte container lead (format/spec.md §2.1):
 *   bytes 0..4 = ASCII "CAIRN"
 *   byte  7    = flags (bit 0 = 0 for .cairn tape, bit 0 = 1 for .tail sidecar)
 */
export function validateTapeLead(
	bytes: Uint8Array,
	kind: TapeKind,
	maxBytes: number,
): TapeValidationResult {
	const label = kind === "cairn" ? "Tape (.cairn)" : "Tail sidecar (.tail)";
	if (bytes.byteLength === 0) {
		return { ok: false, code: "empty_file", message: `${label} is empty.` };
	}
	if (bytes.byteLength > maxBytes) {
		const maxKiB = Math.round(maxBytes / 1024);
		return {
			ok: false,
			code: "file_too_large",
			message: `${label} exceeds the ${maxKiB} KiB upload limit.`,
		};
	}
	if (bytes.byteLength < CAIRN_LEAD_BYTES) {
		return {
			ok: false,
			code: "invalid_magic",
			message: `${label} is not a valid Cairn file (too short).`,
		};
	}
	for (let i = 0; i < CAIRN_MAGIC.length; i++) {
		if (bytes[i] !== CAIRN_MAGIC[i]) {
			return {
				ok: false,
				code: "invalid_magic",
				message: `${label} is not a valid Cairn file (missing CAIRN header).`,
			};
		}
	}
	const flags = bytes[7];
	const isTailFlag = (flags & 1) === 1;
	if (kind === "cairn" && isTailFlag) {
		return {
			ok: false,
			code: "wrong_file_kind",
			message: "Expected a .cairn tape file, but got a .tail sidecar.",
		};
	}
	if (kind === "tail" && !isTailFlag) {
		return {
			ok: false,
			code: "wrong_file_kind",
			message: "Expected a .cairn.tail sidecar, but got a main .cairn tape.",
		};
	}
	return { ok: true, size: bytes.byteLength };
}

export function getClientIp(request: Request): string {
	const cfIp = request.headers.get("CF-Connecting-IP");
	if (cfIp && cfIp.trim().length > 0) return cfIp.trim();
	const forwarded = request.headers.get("X-Forwarded-For");
	if (forwarded) {
		const first = forwarded.split(",")[0]?.trim();
		if (first) return first;
	}
	return "127.0.0.1";
}

export function utcDayString(nowUnix: number): string {
	return new Date(nowUnix * 1000).toISOString().slice(0, 10);
}

export function utcHourBucket(nowUnix: number): string {
	return new Date(nowUnix * 1000).toISOString().slice(0, 13);
}

export function htmlHeaders(
	options: { allowTurnstile?: boolean; noIndex?: boolean } = {},
): Headers {
	const csp = options.allowTurnstile
		? "default-src 'none'; style-src 'unsafe-inline'; script-src https://challenges.cloudflare.com; frame-src https://challenges.cloudflare.com; connect-src https://challenges.cloudflare.com; form-action 'self'; frame-ancestors 'none'; base-uri 'none'"
		: "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";

	const headers = new Headers({
		"Content-Type": "text/html; charset=utf-8",
		"Content-Security-Policy": csp,
		"Referrer-Policy": "no-referrer",
		"X-Content-Type-Options": "nosniff",
		"X-Frame-Options": "DENY",
		"Cache-Control": "no-store",
	});
	if (options.noIndex) {
		headers.set("X-Robots-Tag", "noindex, nofollow");
	}
	return headers;
}

export function jsonHeaders(): Headers {
	return new Headers({
		"Content-Type": "application/json; charset=utf-8",
		"Referrer-Policy": "no-referrer",
		"X-Content-Type-Options": "nosniff",
		"Cache-Control": "no-store",
	});
}

export function downloadHeaders(filename: string, size?: number): Headers {
	const headers = new Headers({
		"Content-Type": "application/octet-stream",
		"Content-Disposition": `attachment; filename="${filename}"`,
		"Content-Security-Policy": "default-src 'none'; sandbox",
		"Referrer-Policy": "no-referrer",
		"X-Content-Type-Options": "nosniff",
		"X-Frame-Options": "DENY",
		"Cache-Control": "private, no-store",
	});
	if (typeof size === "number" && Number.isFinite(size)) {
		headers.set("Content-Length", String(size));
	}
	return headers;
}
