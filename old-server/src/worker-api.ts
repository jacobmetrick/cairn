import { claimNextQueuedReplay, recordReplayResult } from "./db.ts";
import { buildSignedDownloadUrl } from "./admin.ts";
import { jsonHeaders, sanitizeOptionalText, timingSafeEqualStrings } from "./security.ts";
import { isReplayTerminalStatus, type ServerConfig } from "./types.ts";

const WORKER_RESULT_ROUTE = /^\/api\/worker\/results\/(\d+)$/;

async function verifyWorkerBearer(request: Request, env: Env): Promise<boolean> {
	if (!env.WORKER_API_KEY || env.WORKER_API_KEY.length === 0) {
		return false;
	}
	const auth = request.headers.get("Authorization") ?? "";
	if (!auth.startsWith("Bearer ")) {
		return false;
	}
	const provided = auth.slice("Bearer ".length).trim();
	if (provided.length === 0) {
		return false;
	}
	return timingSafeEqualStrings(provided, env.WORKER_API_KEY);
}

/**
 * Phase 4 sealed VM (`solomon`) API:
 * - Scoped strictly to claiming queued tapes and posting bounded replay results.
 * - Never exposes report description, contact, or admin notes.
 * - Treats all posted result fields as untrusted/hostile input (reports-and-sharing.md §6.6).
 */
export async function handleWorkerApiRequest(
	request: Request,
	url: URL,
	env: Env,
	config: ServerConfig,
	nowUnix: number,
): Promise<Response> {
	if (!(await verifyWorkerBearer(request, env))) {
		return new Response(JSON.stringify({ error: "unauthorized" }), {
			status: 401,
			headers: jsonHeaders(),
		});
	}

	if (request.method === "POST" && url.pathname === "/api/worker/claim") {
		const job = await claimNextQueuedReplay(env.DB, nowUnix);
		if (!job) {
			return new Response(null, { status: 204, headers: jsonHeaders() });
		}

		const useLocalPrefix = config.localDev && url.hostname !== config.publicHost;
		const cairnUrl = await buildSignedDownloadUrl({
			env,
			config,
			reportId: job.id,
			kind: "cairn",
			nowUnix,
			requestUrl: url,
			useLocalPrefix,
			ttlSeconds: 600,
		});
		const tailUrl = job.tail_r2_key
			? await buildSignedDownloadUrl({
					env,
					config,
					reportId: job.id,
					kind: "tail",
					nowUnix,
					requestUrl: url,
					useLocalPrefix,
					ttlSeconds: 600,
				})
			: null;

		return new Response(
			JSON.stringify({
				report_id: job.id,
				tape_bytes: job.tape_bytes,
				tape_sha256: job.tape_sha256,
				tail_bytes: job.tail_bytes,
				tail_sha256: job.tail_sha256,
				game_version: job.game_version,
				recorder_version: job.recorder_version,
				playback_version: job.playback_version,
				os: job.os,
				download_urls: {
					cairn: cairnUrl,
					tail: tailUrl,
				},
			}),
			{ status: 200, headers: jsonHeaders() },
		);
	}

	const match = WORKER_RESULT_ROUTE.exec(url.pathname);
	if (request.method === "POST" && match) {
		const contentLength = Number.parseInt(request.headers.get("Content-Length") ?? "0", 10);
		if (Number.isFinite(contentLength) && contentLength > 32_768) {
			return new Response(JSON.stringify({ error: "payload_too_large" }), {
				status: 413,
				headers: jsonHeaders(),
			});
		}

		let body: Record<string, unknown>;
		try {
			body = (await request.json()) as Record<string, unknown>;
		} catch {
			return new Response(JSON.stringify({ error: "invalid_json" }), {
				status: 400,
				headers: jsonHeaders(),
			});
		}

		const statusRaw = typeof body.status === "string" ? body.status : "";
		if (!isReplayTerminalStatus(statusRaw)) {
			return new Response(JSON.stringify({ error: "invalid_status" }), {
				status: 400,
				headers: jsonHeaders(),
			});
		}

		const reportId = Number.parseInt(match[1], 10);
		const summary = sanitizeOptionalText(body.summary, 500, { allowNewlines: false });
		const causeKey = sanitizeOptionalText(body.cause_key, 200, { allowNewlines: false });
		let detailJson: string | null = null;
		if (body.detail !== undefined && body.detail !== null) {
			const serialized =
				typeof body.detail === "string" ? body.detail : JSON.stringify(body.detail);
			detailJson = sanitizeOptionalText(serialized, 8000, { allowNewlines: true });
		}

		const updated = await recordReplayResult(env.DB, {
			reportId,
			status: statusRaw,
			summary,
			detailJson,
			causeKey,
			nowUnix,
		});
		if (!updated) {
			return new Response(JSON.stringify({ error: "not_found" }), {
				status: 404,
				headers: jsonHeaders(),
			});
		}

		return new Response(JSON.stringify({ ok: true, report_id: reportId, status: statusRaw }), {
			status: 200,
			headers: jsonHeaders(),
		});
	}

	return new Response(JSON.stringify({ error: "not_found" }), {
		status: 404,
		headers: jsonHeaders(),
	});
}
