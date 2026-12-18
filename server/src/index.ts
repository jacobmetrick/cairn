import { handleAdminRequest } from "./admin.ts";
import {
	checkRateLimits,
	deleteReportAndObjects,
	findReportById,
	findReportByTokenHash,
	getRuntimeSwitches,
	getTotalStorageBytes,
	insertReport,
	recordRateLimitHit,
	runRetentionCleanup,
} from "./db.ts";
import { handleDownloadRequest } from "./downloads.ts";
import {
	renderDeletedPage,
	renderErrorPage,
	renderPrivacyPage,
	renderReportFormPage,
	renderStatusPage,
} from "./pages.ts";
import {
	generatePrivateToken,
	getClientIp,
	hashIpForDay,
	htmlHeaders,
	jsonHeaders,
	sanitizeOptionalText,
	sanitizeText,
	sha256Hex,
	timingSafeEqualStrings,
	utcDayString,
	validateTapeLead,
} from "./security.ts";
import { verifyTurnstileToken } from "./turnstile.ts";
import {
	missingProductionSettings,
	parseConfig,
	type ReportSource,
	type ServerConfig,
} from "./types.ts";
import { handleWorkerApiRequest } from "./worker-api.ts";

function wantsJson(request: Request): boolean {
	const accept = request.headers.get("Accept") ?? "";
	const contentType = request.headers.get("Content-Type") ?? "";
	return (
		contentType.includes("application/json") ||
		(accept.includes("application/json") && !accept.includes("text/html"))
	);
}

interface ParsedSubmission {
	source: ReportSource;
	description: string;
	contact: string | null;
	keepForTesting: boolean;
	gameVersion: string | null;
	recorderVersion: string | null;
	playbackVersion: string | null;
	os: string | null;
	replayOutcome: string | null;
	seed: string | null;
	modsJson: string | null;
	turnstileToken: string;
	tapeFile: File | null;
	tailFile: File | null;
}

function getFormString(form: FormData, name: string): string {
	const value = form.get(name);
	return typeof value === "string" ? value : "";
}

function getFormFile(form: FormData, name: string): File | null {
	const value = form.get(name);
	if (value && typeof value !== "string" && value.size > 0) {
		return value;
	}
	return null;
}

async function parseSubmissionRequest(
	request: Request,
	config: ServerConfig,
): Promise<
	| { ok: true; data: ParsedSubmission }
	| { ok: false; status: number; code: string; message: string }
> {
	const maxRequestBytes = config.maxTapeBytes + config.maxTailBytes + 262_144;
	const contentLengthRaw = request.headers.get("Content-Length");
	if (contentLengthRaw) {
		const contentLength = Number.parseInt(contentLengthRaw, 10);
		if (Number.isFinite(contentLength) && contentLength > maxRequestBytes) {
			return {
				ok: false,
				status: 413,
				code: "payload_too_large",
				message: "Upload exceeds the maximum allowed request size.",
			};
		}
	}

	const contentType = request.headers.get("Content-Type") ?? "";
	if (contentType.includes("application/json")) {
		let body: Record<string, unknown>;
		try {
			body = (await request.json()) as Record<string, unknown>;
		} catch {
			return { ok: false, status: 400, code: "invalid_json", message: "Invalid JSON body." };
		}
		const source: ReportSource = body.source === "game" ? "game" : "web";
		return {
			ok: true,
			data: {
				source,
				description: sanitizeText(body.description, 4000, { allowNewlines: true }),
				contact: sanitizeOptionalText(body.contact, 200),
				keepForTesting: body.keep_for_testing === true || body.keep_for_testing === "1",
				gameVersion: sanitizeOptionalText(body.game_version, 64),
				recorderVersion: sanitizeOptionalText(body.recorder_version, 64),
				playbackVersion: sanitizeOptionalText(body.playback_version, 64),
				os: sanitizeOptionalText(body.os, 64),
				replayOutcome: sanitizeOptionalText(body.replay_outcome, 64),
				seed: sanitizeOptionalText(body.seed, 64),
				modsJson: sanitizeOptionalText(
					typeof body.mods === "string"
						? body.mods
						: body.mods !== undefined
							? JSON.stringify(body.mods)
							: null,
					4000,
					{ allowNewlines: true },
				),
				turnstileToken:
					typeof body["cf-turnstile-response"] === "string" ? body["cf-turnstile-response"] : "",
				tapeFile: null,
				tailFile: null,
			},
		};
	}

	if (
		contentType.includes("multipart/form-data") ||
		contentType.includes("application/x-www-form-urlencoded")
	) {
		let form: FormData;
		try {
			form = await request.formData();
		} catch {
			return {
				ok: false,
				status: 400,
				code: "invalid_form",
				message: "Could not read form submission.",
			};
		}
		const sourceRaw = form.get("source");
		const source: ReportSource = sourceRaw === "game" ? "game" : "web";
		return {
			ok: true,
			data: {
				source,
				description: sanitizeText(form.get("description"), 4000, { allowNewlines: true }),
				contact: sanitizeOptionalText(form.get("contact"), 200),
				keepForTesting:
					form.get("keep_for_testing") === "1" || form.get("keep_for_testing") === "true",
				gameVersion: sanitizeOptionalText(form.get("game_version"), 64),
				recorderVersion: sanitizeOptionalText(form.get("recorder_version"), 64),
				playbackVersion: sanitizeOptionalText(form.get("playback_version"), 64),
				os: sanitizeOptionalText(form.get("os"), 64),
				replayOutcome: sanitizeOptionalText(form.get("replay_outcome"), 64),
				seed: sanitizeOptionalText(form.get("seed"), 64),
				modsJson: sanitizeOptionalText(form.get("mods_json"), 4000, { allowNewlines: true }),
				turnstileToken: getFormString(form, "cf-turnstile-response"),
				tapeFile: getFormFile(form, "tape"),
				tailFile: getFormFile(form, "tail"),
			},
		};
	}

	return {
		ok: false,
		status: 415,
		code: "unsupported_media_type",
		message: "Expected multipart/form-data or application/json.",
	};
}

function submitErrorResponse(params: {
	asJson: boolean;
	status: number;
	code: string;
	message: string;
	config: ServerConfig;
	webUrl?: string;
	draft?: Pick<ParsedSubmission, "description" | "contact" | "keepForTesting">;
}): Response {
	if (params.asJson) {
		return new Response(
			JSON.stringify({
				error: params.code,
				message: params.message,
				...(params.webUrl ? { web_url: params.webUrl } : {}),
			}),
			{ status: params.status, headers: jsonHeaders() },
		);
	}
	const useTurnstile = params.config.requireTurnstile && params.config.turnstileSiteKey.length > 0;
	const html = renderReportFormPage({
		config: params.config,
		paused: false,
		errorMessage: params.message,
		draftDescription: params.draft?.description,
		draftContact: params.draft?.contact ?? "",
		draftKeepForTesting: params.draft?.keepForTesting,
	});
	return new Response(html, {
		status: params.status,
		headers: htmlHeaders({ allowTurnstile: useTurnstile }),
	});
}

async function handleSubmitReport(
	request: Request,
	url: URL,
	env: Env,
	config: ServerConfig,
	nowUnix: number,
): Promise<Response> {
	const asJson = wantsJson(request);
	const webUrl = config.localDev ? `${url.origin}/` : `https://${config.publicHost}/`;

	const parsed = await parseSubmissionRequest(request, config);
	if (!parsed.ok) {
		return submitErrorResponse({
			asJson,
			status: parsed.status,
			code: parsed.code,
			message: parsed.message,
			config,
		});
	}

	const data = parsed.data;
	const switches = await getRuntimeSwitches(env.DB);
	if (data.source === "web" && !switches.webReportsEnabled) {
		return submitErrorResponse({
			asJson,
			status: 503,
			code: "reports_paused",
			message: "Reports are paused right now. Please try again later.",
			config,
			draft: data,
		});
	}
	if (data.source === "game" && !switches.gameReportsEnabled) {
		return submitErrorResponse({
			asJson: true,
			status: 503,
			code: "game_reports_paused",
			message: "In-game reports are paused. Please open the report web page instead.",
			config,
			webUrl,
		});
	}

	// Turnstile verification on public web submissions
	if (data.source === "web" && config.requireTurnstile) {
		const expectedHostnames = new Set<string>([config.publicHost]);
		if (config.localDev) {
			expectedHostnames.add("localhost");
			expectedHostnames.add("127.0.0.1");
		}
		const tsCheck = await verifyTurnstileToken({
			token: data.turnstileToken,
			secret: env.TURNSTILE_SECRET,
			clientIp: getClientIp(request),
			expectedHostnames,
		});
		if (!tsCheck.ok) {
			return submitErrorResponse({
				asJson,
				status: 403,
				code: "turnstile_failed",
				message: "Robot check failed. Please complete the verification and try again.",
				config,
				draft: data,
			});
		}
	}

	if (data.description.length === 0) {
		return submitErrorResponse({
			asJson,
			status: 400,
			code: "description_required",
			message: "Please describe what went wrong.",
			config,
			draft: data,
		});
	}

	if (data.tailFile && !data.tapeFile) {
		return submitErrorResponse({
			asJson,
			status: 400,
			code: "tail_without_tape",
			message: "A .cairn.tail sidecar can only be attached together with its .cairn tape.",
			config,
			draft: data,
		});
	}

	// Check file sizes BEFORE reading bytes into memory
	if (data.tapeFile && data.tapeFile.size > config.maxTapeBytes) {
		return submitErrorResponse({
			asJson,
			status: 413,
			code: "tape_too_large",
			message: `Tape (.cairn) exceeds the ${Math.round(config.maxTapeBytes / 1024)} KiB upload limit.`,
			config,
			draft: data,
		});
	}
	if (data.tailFile && data.tailFile.size > config.maxTailBytes) {
		return submitErrorResponse({
			asJson,
			status: 413,
			code: "tail_too_large",
			message: `Tail sidecar (.tail) exceeds the ${Math.round(config.maxTailBytes / 1024)} KiB upload limit.`,
			config,
			draft: data,
		});
	}

	// Rate limits (daily-rotating HMAC of client IP) + global / in-game caps
	const day = utcDayString(nowUnix);
	// Production refuses to run without IP_HASH_SECRET (missingProductionSettings).
	const ipSecret = env.IP_HASH_SECRET || (config.localDev ? "local-dev-ip-secret" : "");
	if (!ipSecret) throw new Error("IP_HASH_SECRET is not set");
	const ipHash = await hashIpForDay(ipSecret, day, getClientIp(request));
	const rl = await checkRateLimits(env.DB, config, data.source, ipHash, nowUnix);
	if (!rl.allowed) {
		if (rl.reason === "game_daily") {
			return submitErrorResponse({
				asJson: true,
				status: 429,
				code: "game_reports_paused",
				message:
					"In-game reports have reached today's limit. Please use the report web page instead.",
				config,
				webUrl,
			});
		}
		if (rl.reason === "global_daily") {
			return submitErrorResponse({
				asJson,
				status: 503,
				code: "reports_paused",
				message: "Reports are paused for today. Please try again tomorrow.",
				config,
				draft: data,
			});
		}
		return submitErrorResponse({
			asJson,
			status: 429,
			code: "rate_limited",
			message: "Too many reports from your connection. Please wait a bit before sending another.",
			config,
			draft: data,
		});
	}

	// Validate tape / tail lead bytes WITHOUT unpacking or parsing
	let tapeBytes: Uint8Array | null = null;
	let tapeSha256: string | null = null;
	if (data.tapeFile) {
		tapeBytes = new Uint8Array(await data.tapeFile.arrayBuffer());
		const check = validateTapeLead(tapeBytes, "cairn", config.maxTapeBytes);
		if (!check.ok) {
			return submitErrorResponse({
				asJson,
				status: 400,
				code: check.code,
				message: check.message,
				config,
				draft: data,
			});
		}
		tapeSha256 = await sha256Hex(tapeBytes);
	}

	let tailBytes: Uint8Array | null = null;
	let tailSha256: string | null = null;
	if (data.tailFile) {
		tailBytes = new Uint8Array(await data.tailFile.arrayBuffer());
		const check = validateTapeLead(tailBytes, "tail", config.maxTailBytes);
		if (!check.ok) {
			return submitErrorResponse({
				asJson,
				status: 400,
				code: check.code,
				message: check.message,
				config,
				draft: data,
			});
		}
		tailSha256 = await sha256Hex(tailBytes);
	}

	// Enforce total storage cap before writing to R2
	const incomingBytes = (tapeBytes?.byteLength ?? 0) + (tailBytes?.byteLength ?? 0);
	if (incomingBytes > 0) {
		const currentBytes = await getTotalStorageBytes(env.DB);
		if (currentBytes + incomingBytes > config.maxStorageBytes) {
			return submitErrorResponse({
				asJson,
				status: 503,
				code: "storage_cap_reached",
				message: "Reports are paused because storage is full. Please try again later.",
				config,
				draft: data,
			});
		}
	}

	// Store opaque blobs in R2 under random UUID keys
	const tapeR2Key = tapeBytes ? `reports/${crypto.randomUUID()}.cairn` : null;
	const tailR2Key = tailBytes ? `reports/${crypto.randomUUID()}.tail` : null;
	try {
		if (tapeR2Key && tapeBytes) {
			await env.TAPES.put(tapeR2Key, tapeBytes, {
				httpMetadata: { contentType: "application/octet-stream" },
			});
		}
		if (tailR2Key && tailBytes) {
			await env.TAPES.put(tailR2Key, tailBytes, {
				httpMetadata: { contentType: "application/octet-stream" },
			});
		}
	} catch (err) {
		// Clean up any partial R2 write
		if (tapeR2Key) await env.TAPES.delete(tapeR2Key).catch(() => {});
		if (tailR2Key) await env.TAPES.delete(tailR2Key).catch(() => {});
		throw err;
	}

	const privateToken = generatePrivateToken();
	const tokenHash = await sha256Hex(privateToken);

	let reportId: number;
	try {
		reportId = await insertReport(env.DB, {
			tokenHash,
			source: data.source,
			description: data.description,
			contact: data.contact,
			keepForTesting: data.keepForTesting,
			gameVersion: data.gameVersion,
			recorderVersion: data.recorderVersion,
			playbackVersion: data.playbackVersion,
			os: data.os,
			replayOutcome: data.replayOutcome,
			seed: data.seed,
			modsJson: data.modsJson,
			tapeR2Key,
			tapeBytes: tapeBytes?.byteLength ?? 0,
			tapeSha256,
			tailR2Key,
			tailBytes: tailBytes?.byteLength ?? 0,
			tailSha256,
			nowUnix,
		});
		await recordRateLimitHit(env.DB, data.source, ipHash, nowUnix);
	} catch (err) {
		// Avoid orphaned R2 objects if D1 write fails
		const cleanupKeys = [tapeR2Key, tailR2Key].filter((k): k is string => k !== null);
		if (cleanupKeys.length > 0) {
			await env.TAPES.delete(cleanupKeys).catch(() => {});
		}
		throw err;
	}

	console.log(
		JSON.stringify({
			event: "report_created",
			report_id: reportId,
			source: data.source,
			has_tape: Boolean(tapeR2Key),
			tape_bytes: tapeBytes?.byteLength ?? 0,
		}),
	);

	const origin = config.localDev ? url.origin : `https://${config.publicHost}`;
	const statusUrl = `${origin}/r?t=${encodeURIComponent(privateToken)}`;

	if (asJson || data.source === "game") {
		return new Response(
			JSON.stringify({
				id: reportId,
				state: "new",
				status_url: statusUrl,
			}),
			{ status: 201, headers: jsonHeaders() },
		);
	}

	return new Response(null, {
		status: 303,
		headers: {
			Location: `/r?t=${encodeURIComponent(privateToken)}&sent=1`,
			"Referrer-Policy": "no-referrer",
			"Cache-Control": "no-store",
		},
	});
}

async function handlePrivateStatusPage(
	url: URL,
	env: Env,
	config: ServerConfig,
): Promise<Response> {
	const token = url.searchParams.get("t") ?? "";
	if (token.length < 16 || token.length > 128) {
		return new Response(
			renderErrorPage(
				"Report not found",
				"This report link is invalid or the report has been deleted.",
			),
			{ status: 404, headers: htmlHeaders({ noIndex: true }) },
		);
	}

	const tokenHash = await sha256Hex(token);
	const report = await findReportByTokenHash(env.DB, tokenHash);
	if (!report || !(await timingSafeEqualStrings(report.token_hash, tokenHash))) {
		return new Response(
			renderErrorPage(
				"Report not found",
				"This report link is invalid or the report has been deleted.",
			),
			{ status: 404, headers: htmlHeaders({ noIndex: true }) },
		);
	}

	const canonical = report.duplicate_of_id
		? await findReportById(env.DB, report.duplicate_of_id)
		: null;
	const origin = config.localDev ? url.origin : `https://${config.publicHost}`;
	const privateUrl = `${origin}/r?t=${encodeURIComponent(token)}`;
	const justSubmitted = url.searchParams.get("sent") === "1";

	const html = renderStatusPage({
		report,
		canonical,
		token,
		privateUrl,
		justSubmitted,
		config,
	});
	return new Response(html, { status: 200, headers: htmlHeaders({ noIndex: true }) });
}

async function handlePrivateDelete(request: Request, env: Env): Promise<Response> {
	const form = await request.formData();
	const token = getFormString(form, "token");
	const confirm = getFormString(form, "confirm");

	if (confirm !== "yes") {
		return new Response(
			renderErrorPage(
				"Confirmation required",
				"Please tick the confirmation box to delete your report.",
			),
			{ status: 400, headers: htmlHeaders({ noIndex: true }) },
		);
	}
	if (token.length < 16 || token.length > 128) {
		return new Response(
			renderErrorPage(
				"Report not found",
				"This report link is invalid or the report was already deleted.",
			),
			{ status: 404, headers: htmlHeaders({ noIndex: true }) },
		);
	}

	const tokenHash = await sha256Hex(token);
	const report = await findReportByTokenHash(env.DB, tokenHash);
	if (!report || !(await timingSafeEqualStrings(report.token_hash, tokenHash))) {
		return new Response(
			renderErrorPage(
				"Report not found",
				"This report link is invalid or the report was already deleted.",
			),
			{ status: 404, headers: htmlHeaders({ noIndex: true }) },
		);
	}

	await deleteReportAndObjects(env.DB, env.TAPES, report);
	console.log(JSON.stringify({ event: "report_deleted_by_reporter", report_id: report.id }));

	return new Response(renderDeletedPage(report.id), {
		status: 200,
		headers: htmlHeaders({ noIndex: true }),
	});
}

async function routeRequest(request: Request, env: Env, nowUnix: number): Promise<Response> {
	const config = parseConfig(env);
	const url = new URL(request.url);
	const hostname = url.hostname.toLowerCase();

	const missing = missingProductionSettings(config, env);
	if (missing.length > 0) {
		console.error(JSON.stringify({ event: "misconfigured", missing }));
		return new Response("Service unavailable", {
			status: 503,
			headers: { "Content-Type": "text/plain; charset=utf-8", "Cache-Control": "no-store" },
		});
	}

	// 1. Isolated download host (never serves HTML)
	if (hostname === config.downloadHost) {
		return handleDownloadRequest(request, url.pathname, url.searchParams, env, nowUnix);
	}
	if (config.localDev && url.pathname.startsWith("/_dl/")) {
		const stripped = url.pathname.slice("/_dl".length) || "/";
		return handleDownloadRequest(request, stripped, url.searchParams, env, nowUnix);
	}

	// 2. Isolated admin host (behind Cloudflare Access)
	if (hostname === config.adminHost) {
		return handleAdminRequest(request, url, url.pathname, "", env, config, nowUnix);
	}
	if (config.localDev && (url.pathname === "/_admin" || url.pathname.startsWith("/_admin/"))) {
		const stripped = url.pathname.slice("/_admin".length) || "/";
		return handleAdminRequest(request, url, stripped, "/_admin", env, config, nowUnix);
	}

	// Any other host name (a *.workers.dev or preview address, should one exist) gets nothing.
	if (!config.localDev && hostname !== config.publicHost) {
		return new Response("Not Found", { status: 404 });
	}

	// 3. Public host routes (form, privacy, private status/delete, report API, worker API)
	if (request.method === "GET" && url.pathname === "/health") {
		return new Response(JSON.stringify({ ok: true }), { status: 200, headers: jsonHeaders() });
	}

	if (url.pathname.startsWith("/api/worker/")) {
		return handleWorkerApiRequest(request, url, env, config, nowUnix);
	}

	if (request.method === "GET" && url.pathname === "/") {
		const [switches, totalBytes] = await Promise.all([
			getRuntimeSwitches(env.DB),
			getTotalStorageBytes(env.DB),
		]);
		const paused = !switches.webReportsEnabled || totalBytes >= config.maxStorageBytes;
		const useTurnstile = !paused && config.requireTurnstile && config.turnstileSiteKey.length > 0;
		const html = renderReportFormPage({ config, paused });
		return new Response(html, {
			status: 200,
			headers: htmlHeaders({ allowTurnstile: useTurnstile }),
		});
	}

	if (request.method === "GET" && url.pathname === "/privacy") {
		return new Response(renderPrivacyPage(config), {
			status: 200,
			headers: htmlHeaders(),
		});
	}

	if (request.method === "POST" && url.pathname === "/api/reports") {
		return handleSubmitReport(request, url, env, config, nowUnix);
	}

	if (request.method === "GET" && url.pathname === "/r") {
		return handlePrivateStatusPage(url, env, config);
	}

	if (request.method === "POST" && url.pathname === "/r/delete") {
		return handlePrivateDelete(request, env);
	}

	return new Response(renderErrorPage("Not Found", "The page you requested does not exist."), {
		status: 404,
		headers: htmlHeaders({ noIndex: true }),
	});
}

export default {
	async fetch(request: Request, env: Env): Promise<Response> {
		const nowUnix = Math.floor(Date.now() / 1000);
		try {
			return await routeRequest(request, env, nowUnix);
		} catch (error) {
			const url = new URL(request.url);
			console.error(
				JSON.stringify({
					event: "unhandled_error",
					method: request.method,
					path: url.pathname,
					error: error instanceof Error ? error.message : String(error),
				}),
			);
			if (wantsJson(request)) {
				return new Response(JSON.stringify({ error: "internal_error" }), {
					status: 500,
					headers: jsonHeaders(),
				});
			}
			return new Response(
				renderErrorPage(
					"Something went wrong",
					"An unexpected server error occurred. Please try again later.",
				),
				{ status: 500, headers: htmlHeaders({ noIndex: true }) },
			);
		}
	},

	async scheduled(_controller: ScheduledController, env: Env): Promise<void> {
		const config = parseConfig(env);
		const nowUnix = Math.floor(Date.now() / 1000);
		const summary = await runRetentionCleanup(env.DB, env.TAPES, config, nowUnix);
		console.log(JSON.stringify({ event: "retention_cleanup", ...summary }));
	},
} satisfies ExportedHandler<Env>;
