import { findReportById } from "./db.ts";
import { downloadHeaders, type TapeKind, verifyDownloadToken } from "./security.ts";

const TAPE_PATH_REGEX = /^\/tape\/(\d+)\/(cairn|tail)$/;

/**
 * Isolated download host handler (`DOWNLOAD_HOST`).
 * Serves ONLY signed binary tape downloads from private R2 as attachments.
 * Never serves HTML, never reveals report text or contact details.
 */
export async function handleDownloadRequest(
	request: Request,
	pathname: string,
	searchParams: URLSearchParams,
	env: Env,
	nowUnix: number,
): Promise<Response> {
	if (request.method !== "GET" && request.method !== "HEAD") {
		return new Response("Method Not Allowed", { status: 405 });
	}

	const match = TAPE_PATH_REGEX.exec(pathname);
	if (!match) {
		return new Response("Not Found", { status: 404 });
	}

	const reportId = Number.parseInt(match[1], 10);
	const kind = match[2] as TapeKind;
	const expRaw = searchParams.get("exp") ?? "";
	const sig = searchParams.get("sig") ?? "";
	const expiresUnix = Number.parseInt(expRaw, 10);

	if (!env.DOWNLOAD_SIGNING_SECRET) {
		return new Response("Download signing unavailable", { status: 503 });
	}

	const valid = await verifyDownloadToken(
		env.DOWNLOAD_SIGNING_SECRET,
		reportId,
		kind,
		expiresUnix,
		sig,
		nowUnix,
	);
	if (!valid) {
		return new Response("Forbidden", { status: 403 });
	}

	const report = await findReportById(env.DB, reportId);
	if (!report) {
		return new Response("Not Found", { status: 404 });
	}

	const r2Key = kind === "cairn" ? report.tape_r2_key : report.tail_r2_key;
	if (!r2Key) {
		return new Response("Not Found", { status: 404 });
	}

	const object = await env.TAPES.get(r2Key);
	if (!object) {
		return new Response("Not Found", { status: 404 });
	}

	const filename = kind === "cairn" ? `report-${reportId}.cairn` : `report-${reportId}.cairn.tail`;
	const headers = downloadHeaders(filename, object.size);

	if (request.method === "HEAD") {
		await object.body?.cancel();
		return new Response(null, { status: 200, headers });
	}

	// Stream R2 object body directly without buffering in Worker memory.
	return new Response(object.body, { status: 200, headers });
}
