export const TURNSTILE_ACTION = "report";

interface SiteverifyResponse {
	success: boolean;
	action?: string;
	hostname?: string;
	"error-codes"?: string[];
}

export interface TurnstileCheckResult {
	ok: boolean;
	reason?: string;
}

/**
 * Canonical server-side Cloudflare Turnstile verification.
 * Requires success === true, action === "report", and an expected frontend hostname.
 * Fails closed on network, HTTP, timeout, or JSON errors.
 */
export async function verifyTurnstileToken(params: {
	token: string;
	secret: string;
	clientIp: string;
	expectedHostnames: ReadonlySet<string>;
	fetchImpl?: typeof fetch;
}): Promise<TurnstileCheckResult> {
	const { token, secret, clientIp, expectedHostnames } = params;
	const fetchFn = params.fetchImpl ?? fetch;

	if (!secret || secret.trim().length === 0) {
		return { ok: false, reason: "turnstile_unconfigured" };
	}
	if (typeof token !== "string" || token.length === 0 || token.length > 2048) {
		return { ok: false, reason: "missing_or_invalid_token" };
	}
	if (expectedHostnames.size === 0) {
		return { ok: false, reason: "no_expected_hostnames" };
	}

	let parsed: SiteverifyResponse;
	try {
		const res = await fetchFn("https://challenges.cloudflare.com/turnstile/v0/siteverify", {
			method: "POST",
			headers: { "Content-Type": "application/x-www-form-urlencoded" },
			signal: AbortSignal.timeout(10_000),
			body: new URLSearchParams({
				secret,
				response: token,
				remoteip: clientIp,
			}),
		});
		if (!res.ok) {
			return { ok: false, reason: `siteverify_http_${res.status}` };
		}
		parsed = (await res.json()) as SiteverifyResponse;
	} catch {
		return { ok: false, reason: "siteverify_network_error" };
	}

	if (!parsed.success) {
		return { ok: false, reason: "siteverify_rejected" };
	}
	if (parsed.action !== TURNSTILE_ACTION) {
		return { ok: false, reason: "siteverify_action_mismatch" };
	}
	if (!parsed.hostname || !expectedHostnames.has(parsed.hostname.toLowerCase())) {
		return { ok: false, reason: "siteverify_hostname_mismatch" };
	}

	return { ok: true };
}
