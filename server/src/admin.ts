import {
	deleteReportAndObjects,
	findExactTapeDuplicates,
	findReportById,
	getDashboardStats,
	getRuntimeSwitches,
	listMergedChildren,
	listReports,
	queueReportForReplay,
	type ReportListItem,
	setRuntimeSwitch,
	updateReportAdmin,
} from "./db.ts";
import { formatBytes, formatUtcDate } from "./pages.ts";
import {
	escapeHtml,
	htmlHeaders,
	sanitizeOptionalText,
	signDownloadToken,
	type TapeKind,
} from "./security.ts";
import {
	formatStateLabel,
	isReportState,
	REPORT_STATES,
	type ReportRow,
	type ServerConfig,
	STATE_LABELS,
} from "./types.ts";

const ADMIN_CSS = `
:root { color-scheme: light dark; }
body {
	font-family: system-ui, -apple-system, Segoe UI, Roboto, sans-serif;
	line-height: 1.45;
	max-width: 1120px;
	margin: 1.5rem auto;
	padding: 0 1rem;
}
header { display: flex; justify-content: space-between; align-items: baseline; border-bottom: 1px solid color-mix(in srgb, currentColor 20%, transparent); padding-bottom: 0.6rem; margin-bottom: 1rem; flex-wrap: wrap; gap: 0.5rem; }
header h1 { margin: 0; font-size: 1.35rem; }
.meta-bar { display: flex; gap: 1rem; flex-wrap: wrap; font-size: 0.9rem; margin-bottom: 1rem; }
.pill { border: 1px solid color-mix(in srgb, currentColor 22%, transparent); border-radius: 999px; padding: 0.15rem 0.65rem; font-size: 0.85rem; }
.card { border: 1px solid color-mix(in srgb, currentColor 22%, transparent); border-radius: 6px; padding: 1rem; margin: 1rem 0; }
.grid-2 { display: grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 1rem; }
table { width: 100%; border-collapse: collapse; font-size: 0.9rem; }
th, td { text-align: left; padding: 0.5rem; border-bottom: 1px solid color-mix(in srgb, currentColor 16%, transparent); vertical-align: top; }
form.filters { display: flex; gap: 0.6rem; flex-wrap: wrap; align-items: flex-end; margin-bottom: 1rem; }
form.filters label { display: flex; flex-direction: column; font-size: 0.85rem; font-weight: 600; gap: 0.2rem; }
input, select, textarea, button { font: inherit; padding: 0.4rem 0.55rem; border-radius: 4px; border: 1px solid color-mix(in srgb, currentColor 30%, transparent); }
textarea { width: 100%; box-sizing: border-box; min-height: 5rem; }
button { cursor: pointer; font-weight: 600; }
button.danger { border-color: #c0392b; color: #c0392b; }
pre.plain { white-space: pre-wrap; word-break: break-word; font-family: inherit; margin: 0.4rem 0 0 0; }
pre.code { white-space: pre-wrap; word-break: break-word; font-family: ui-monospace, SFMono-Regular, Consolas, monospace; font-size: 0.84rem; margin: 0.4rem 0 0 0; }
dl { display: grid; grid-template-columns: max-content 1fr; gap: 0.3rem 1rem; margin: 0; }
dt { font-weight: 600; }
dd { margin: 0; }
.actions { display: flex; gap: 0.6rem; flex-wrap: wrap; align-items: center; }
`;

function adminLayout(title: string, adminEmail: string, basePrefix: string, body: string): string {
	return `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="referrer" content="no-referrer">
<title>${escapeHtml(title)} — Cairn Admin</title>
<style>${ADMIN_CSS}</style>
</head>
<body>
<header>
	<div>
		<h1><a href="${escapeHtml(basePrefix || "/")}">Cairn Reports Admin</a></h1>
	</div>
	<div style="font-size: 0.85rem; opacity: 0.8;">Signed in as ${escapeHtml(adminEmail)}</div>
</header>
<main>
${body}
</main>
</body>
</html>`;
}

interface AccessJwtPayload {
	aud?: string | string[];
	exp?: number;
	email?: string;
}

interface JwkKey {
	kid: string;
	kty: string;
	alg?: string;
	n?: string;
	e?: string;
}

function base64UrlToBytes(input: string): Uint8Array {
	const padded =
		input.replace(/-/g, "+").replace(/_/g, "/") + "=".repeat((4 - (input.length % 4)) % 4);
	const binary = atob(padded);
	const out = new Uint8Array(binary.length);
	for (let i = 0; i < binary.length; i++) {
		out[i] = binary.charCodeAt(i);
	}
	return out;
}

async function verifyCloudflareAccessJwt(
	jwt: string,
	teamDomain: string,
	expectedAud: string,
	nowUnix: number,
): Promise<string | null> {
	const parts = jwt.split(".");
	if (parts.length !== 3) return null;

	let header: { kid?: string; alg?: string };
	let payload: AccessJwtPayload;
	try {
		header = JSON.parse(new TextDecoder().decode(base64UrlToBytes(parts[0]))) as {
			kid?: string;
			alg?: string;
		};
		payload = JSON.parse(new TextDecoder().decode(base64UrlToBytes(parts[1]))) as AccessJwtPayload;
	} catch {
		return null;
	}

	if (header.alg !== "RS256" || !header.kid) return null;
	if (!payload.exp || payload.exp <= nowUnix) return null;
	const audList = Array.isArray(payload.aud) ? payload.aud : payload.aud ? [payload.aud] : [];
	if (!audList.includes(expectedAud)) return null;

	try {
		const certsUrl = `https://${teamDomain}/cdn-cgi/access/certs`;
		const resp = await fetch(certsUrl, { signal: AbortSignal.timeout(5_000) });
		if (!resp.ok) return null;
		const body = (await resp.json()) as { keys?: JwkKey[] };
		const jwk = body.keys?.find((k) => k.kid === header.kid);
		if (!jwk) return null;

		const key = await crypto.subtle.importKey(
			"jwk",
			jwk,
			{ name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" },
			false,
			["verify"],
		);
		const signingInput = new TextEncoder().encode(`${parts[0]}.${parts[1]}`);
		const signature = base64UrlToBytes(parts[2]);
		const ok = await crypto.subtle.verify("RSASSA-PKCS1-v1_5", key, signature, signingInput);
		if (!ok) return null;
		return payload.email ?? "access-user";
	} catch {
		return null;
	}
}

export async function verifyAdminAccess(
	request: Request,
	config: ServerConfig,
	nowUnix: number,
): Promise<{ ok: true; email: string } | { ok: false }> {
	if (config.localDev) {
		const headerEmail = request.headers.get("Cf-Access-Authenticated-User-Email");
		return { ok: true, email: headerEmail || "local-dev@localhost" };
	}

	const jwt = request.headers.get("Cf-Access-Jwt-Assertion");
	const emailHeader = request.headers.get("Cf-Access-Authenticated-User-Email");

	if (config.accessTeamDomain && config.accessAud) {
		if (!jwt) return { ok: false };
		const verifiedEmail = await verifyCloudflareAccessJwt(
			jwt,
			config.accessTeamDomain,
			config.accessAud,
			nowUnix,
		);
		if (!verifiedEmail) return { ok: false };
		return { ok: true, email: verifiedEmail };
	}

	// Fallback when Access protects the zone/host at the edge without JWKS vars set
	if (emailHeader && emailHeader.trim().length > 0 && jwt && jwt.trim().length > 0) {
		return { ok: true, email: emailHeader.trim() };
	}
	return { ok: false };
}

function isSameOriginPost(request: Request, url: URL): boolean {
	const origin = request.headers.get("Origin");
	if (origin) {
		return origin === url.origin;
	}
	const secFetchSite = request.headers.get("Sec-Fetch-Site");
	if (secFetchSite) {
		return secFetchSite === "same-origin" || secFetchSite === "none";
	}
	// Non-browser test clients omit Origin and Sec-Fetch-Site
	return true;
}

export async function buildSignedDownloadUrl(params: {
	env: Env;
	config: ServerConfig;
	reportId: number;
	kind: TapeKind;
	nowUnix: number;
	requestUrl: URL;
	useLocalPrefix: boolean;
	ttlSeconds?: number;
}): Promise<string> {
	const exp = params.nowUnix + (params.ttlSeconds ?? 300);
	const sig = await signDownloadToken(
		params.env.DOWNLOAD_SIGNING_SECRET,
		params.reportId,
		params.kind,
		exp,
	);
	const query = `exp=${exp}&sig=${sig}`;
	if (params.useLocalPrefix) {
		return `${params.requestUrl.origin}/_dl/tape/${params.reportId}/${params.kind}?${query}`;
	}
	return `https://${params.config.downloadHost}/tape/${params.reportId}/${params.kind}?${query}`;
}

function renderAdminList(params: {
	items: ReportListItem[];
	basePrefix: string;
	adminEmail: string;
	filters: {
		state: string;
		source: string;
		replayStatus: string;
		hasTape: string;
		query: string;
		sort: string;
	};
	stats: Awaited<ReturnType<typeof getDashboardStats>>;
	switches: Awaited<ReturnType<typeof getRuntimeSwitches>>;
	config: ServerConfig;
}): string {
	const { items, basePrefix, adminEmail, filters, stats, switches, config } = params;
	const stateOptions = [
		`<option value="">All states</option>`,
		...REPORT_STATES.map(
			(s) =>
				`<option value="${s}"${filters.state === s ? " selected" : ""}>${escapeHtml(STATE_LABELS[s])}</option>`,
		),
	].join("");

	const rowsHtml =
		items.length === 0
			? `<tr><td colspan="7">No reports match this filter.</td></tr>`
			: items
					.map((r) => {
						const stateLabel = formatStateLabel(r.state, r.fixed_in_version);
						const versions = [
							r.game_version ? `game ${r.game_version}` : null,
							r.recorder_version ? `rec ${r.recorder_version}` : null,
							r.playback_version ? `play ${r.playback_version}` : null,
						]
							.filter(Boolean)
							.join(", ");
						const tapeText = r.tape_r2_key
							? `${formatBytes(r.tape_bytes)}${r.tail_r2_key ? " + tail" : ""}`
							: "none";
						const aiText = r.ai_summary
							? `[${r.ai_area ?? "?"}/${r.ai_urgency ?? "?"}] ${r.ai_summary}`
							: r.ai_status;
						const replayText = r.replay_summary
							? `${r.replay_status}: ${r.replay_summary}`
							: r.replay_status;
						const countBits: string[] = [];
						if (r.same_cause_count > 1) countBits.push(`${r.same_cause_count} same cause`);
						if (r.merged_count > 0) countBits.push(`${r.merged_count} merged`);
						const snippet = r.description.slice(0, 110) + (r.description.length > 110 ? "..." : "");

						return `<tr>
							<td><a href="${escapeHtml(basePrefix)}/reports/${r.id}">#${r.id}</a><br><span style="font-size:0.8rem;opacity:0.75;">${escapeHtml(r.source)}</span></td>
							<td>${escapeHtml(stateLabel)}${r.duplicate_of_id ? `<br><span style="font-size:0.8rem;">dup of #${r.duplicate_of_id}</span>` : ""}</td>
							<td>${escapeHtml(formatUtcDate(r.created_at))}</td>
							<td>${escapeHtml(snippet)}<br><span style="font-size:0.8rem;opacity:0.75;">${escapeHtml(versions || "no version metadata")}</span></td>
							<td>${escapeHtml(tapeText)}</td>
							<td>${escapeHtml(replayText)}${countBits.length ? `<br><span style="font-size:0.8rem;">${escapeHtml(countBits.join(", "))}</span>` : ""}</td>
							<td>${escapeHtml(aiText)}</td>
						</tr>`;
					})
					.join("");

	const body = `
	<div class="meta-bar">
		<span class="pill">Open: ${stats.openReports} / ${stats.totalReports}</span>
		<span class="pill">Queued replays: ${stats.queuedReplays}</span>
		<span class="pill">Today: ${stats.todayGlobalCount}/${config.maxReportsPerDay} (in-game: ${stats.todayGameCount}/${config.maxGameReportsPerDay})</span>
		<span class="pill">Storage: ${escapeHtml(formatBytes(stats.totalStorageBytes))} / ${escapeHtml(formatBytes(config.maxStorageBytes))}</span>
	</div>

	<div class="card">
		<form method="post" action="${escapeHtml(basePrefix)}/settings/switches" class="actions">
			<strong>Intake switches:</strong>
			<label><input type="checkbox" name="web_reports_enabled" value="1"${switches.webReportsEnabled ? " checked" : ""}> Web form enabled</label>
			<label><input type="checkbox" name="game_reports_enabled" value="1"${switches.gameReportsEnabled ? " checked" : ""}> In-game reports enabled</label>
			<button type="submit">Save switches</button>
		</form>
	</div>

	<form method="get" action="${escapeHtml(basePrefix || "/")}" class="filters">
		<label>State<select name="state">${stateOptions}</select></label>
		<label>Source
			<select name="source">
				<option value="">All</option>
				<option value="web"${filters.source === "web" ? " selected" : ""}>Web</option>
				<option value="game"${filters.source === "game" ? " selected" : ""}>Game</option>
			</select>
		</label>
		<label>Tape
			<select name="has_tape">
				<option value="">Any</option>
				<option value="yes"${filters.hasTape === "yes" ? " selected" : ""}>With tape</option>
				<option value="no"${filters.hasTape === "no" ? " selected" : ""}>Text only</option>
			</select>
		</label>
		<label>Replay
			<select name="replay_status">
				<option value="">All</option>
				${[
					"none",
					"queued",
					"running",
					"clean",
					"diverged",
					"stuck",
					"crashed",
					"timeout",
					"refused",
					"cant_replay",
				]
					.map(
						(rs) =>
							`<option value="${rs}"${filters.replayStatus === rs ? " selected" : ""}>${rs}</option>`,
					)
					.join("")}
			</select>
		</label>
		<label>Sort
			<select name="sort">
				<option value="newest"${filters.sort === "newest" ? " selected" : ""}>Newest</option>
				<option value="oldest"${filters.sort === "oldest" ? " selected" : ""}>Oldest</option>
				<option value="state"${filters.sort === "state" ? " selected" : ""}>State</option>
			</select>
		</label>
		<label>Search (ID, seed, version, text)
			<input type="text" name="q" value="${escapeHtml(filters.query)}" placeholder="#id or seed">
		</label>
		<button type="submit">Filter</button>
	</form>

	<table>
		<thead>
			<tr>
				<th>ID</th>
				<th>State</th>
				<th>Submitted</th>
				<th>Summary &amp; Versions</th>
				<th>Tape</th>
				<th>Replay</th>
				<th>AI Suggestion</th>
			</tr>
		</thead>
		<tbody>
			${rowsHtml}
		</tbody>
	</table>`;

	return adminLayout("Reports", adminEmail, basePrefix, body);
}

function renderAdminDetail(params: {
	report: ReportRow;
	basePrefix: string;
	adminEmail: string;
	cairnDownloadUrl: string | null;
	tailDownloadUrl: string | null;
	exactDuplicates: Array<Pick<ReportRow, "id" | "state" | "created_at">>;
	mergedChildren: Array<Pick<ReportRow, "id" | "created_at" | "source">>;
}): string {
	const {
		report,
		basePrefix,
		adminEmail,
		cairnDownloadUrl,
		tailDownloadUrl,
		exactDuplicates,
		mergedChildren,
	} = params;

	const stateOptions = REPORT_STATES.map(
		(s) =>
			`<option value="${s}"${report.state === s ? " selected" : ""}>${escapeHtml(STATE_LABELS[s])}</option>`,
	).join("");

	const downloadHtml = cairnDownloadUrl
		? `<div class="actions">
				<a href="${escapeHtml(cairnDownloadUrl)}">Download .cairn (${escapeHtml(formatBytes(report.tape_bytes))})</a>
				${tailDownloadUrl ? `<a href="${escapeHtml(tailDownloadUrl)}">Download .cairn.tail (${escapeHtml(formatBytes(report.tail_bytes))})</a>` : ""}
				<form method="post" action="${escapeHtml(basePrefix)}/reports/${report.id}/queue-replay" style="display:inline;">
					<button type="submit">Queue replay</button>
				</form>
			</div>
			<p style="font-size:0.84rem;opacity:0.75;">Download links expire in 5 minutes and serve from the isolated download host.</p>`
		: `<p>No tape attached.</p>`;

	const dupHtml =
		exactDuplicates.length > 0
			? `<p>Exact same tape SHA-256: ${exactDuplicates
					.map(
						(d) =>
							`<a href="${escapeHtml(basePrefix)}/reports/${d.id}">#${d.id}</a> (${escapeHtml(d.state)})`,
					)
					.join(", ")}</p>`
			: "";

	const childrenHtml =
		mergedChildren.length > 0
			? `<p>Merged duplicates: ${mergedChildren
					.map((c) => `<a href="${escapeHtml(basePrefix)}/reports/${c.id}">#${c.id}</a>`)
					.join(", ")}</p>`
			: "";

	const body = `
	<p><a href="${escapeHtml(basePrefix || "/")}">&larr; Back to list</a></p>
	<h2>Report #${report.id} — ${escapeHtml(formatStateLabel(report.state, report.fixed_in_version))}</h2>

	<div class="grid-2">
		<div class="card">
			<h3>Metadata</h3>
			<dl>
				<dt>Source</dt><dd>${escapeHtml(report.source)}</dd>
				<dt>Submitted</dt><dd>${escapeHtml(formatUtcDate(report.created_at))}</dd>
				<dt>Closed</dt><dd>${report.closed_at ? escapeHtml(formatUtcDate(report.closed_at)) : "Open"}</dd>
				<dt>Game version</dt><dd>${escapeHtml(report.game_version ?? "—")}</dd>
				<dt>Recorder</dt><dd>${escapeHtml(report.recorder_version ?? "—")}</dd>
				<dt>Playback</dt><dd>${escapeHtml(report.playback_version ?? "—")}</dd>
				<dt>OS</dt><dd>${escapeHtml(report.os ?? "—")}</dd>
				<dt>Replay outcome</dt><dd>${escapeHtml(report.replay_outcome ?? "—")}</dd>
				<dt>Seed</dt><dd>${escapeHtml(report.seed ?? "—")}</dd>
				<dt>Keep for testing</dt><dd>${report.keep_for_testing ? "Yes" : "No"}</dd>
				<dt>Tape SHA-256</dt><dd>${escapeHtml(report.tape_sha256 ?? "—")}</dd>
			</dl>
			${dupHtml}
			${childrenHtml}
		</div>

		<div class="card">
			<h3>Tape &amp; Replay</h3>
			${downloadHtml}
			<dl style="margin-top:0.75rem;">
				<dt>Replay status</dt><dd>${escapeHtml(report.replay_status)}</dd>
				<dt>Cause key</dt><dd>${escapeHtml(report.replay_cause_key ?? "—")}</dd>
				<dt>Summary</dt><dd>${escapeHtml(report.replay_summary ?? "—")}</dd>
			</dl>
			${report.replay_detail_json ? `<pre class="code">${escapeHtml(report.replay_detail_json)}</pre>` : ""}
		</div>
	</div>

	<div class="card">
		<h3>Description (untrusted plain text)</h3>
		<pre class="plain">${escapeHtml(report.description)}</pre>
	</div>

	<div class="grid-2">
		<div class="card">
			<h3>Contact (private — never sent to AI or VM)</h3>
			<pre class="plain">${escapeHtml(report.contact ?? "(none provided)")}</pre>
		</div>

		<div class="card">
			<h3>AI Triage Suggestion (read-only)</h3>
			<dl>
				<dt>Status</dt><dd>${escapeHtml(report.ai_status)}</dd>
				<dt>Area</dt><dd>${escapeHtml(report.ai_area ?? "—")}</dd>
				<dt>Urgency</dt><dd>${escapeHtml(report.ai_urgency ?? "—")}</dd>
				<dt>Likely duplicate</dt><dd>${report.ai_duplicate_of_id ? `#${report.ai_duplicate_of_id}` : "—"}</dd>
				<dt>Summary</dt><dd>${escapeHtml(report.ai_summary ?? "—")}</dd>
			</dl>
		</div>
	</div>

	${report.mods_json ? `<div class="card"><h3>Mods</h3><pre class="code">${escapeHtml(report.mods_json)}</pre></div>` : ""}

	<div class="card">
		<h3>Triage &amp; Update</h3>
		<form method="post" action="${escapeHtml(basePrefix)}/reports/${report.id}/update">
			<div class="grid-2">
				<label>State
					<select name="state">${stateOptions}</select>
				</label>
				<label>Fixed in version (when state is Fixed)
					<input type="text" name="fixed_in_version" maxlength="64" value="${escapeHtml(report.fixed_in_version ?? "")}">
				</label>
				<label>Duplicate of report ID (optional)
					<input type="text" name="duplicate_of_id" maxlength="16" value="${report.duplicate_of_id ? String(report.duplicate_of_id) : ""}">
				</label>
			</div>
			<label style="display:block;margin-top:0.75rem;">Public note (visible on reporter's private status page)
				<textarea name="public_note" maxlength="1000">${escapeHtml(report.public_note ?? "")}</textarea>
			</label>
			<label style="display:block;margin-top:0.75rem;">Internal note (admin only)
				<textarea name="internal_note" maxlength="4000">${escapeHtml(report.internal_note ?? "")}</textarea>
			</label>
			<button type="submit" style="margin-top:0.75rem;">Save changes</button>
		</form>
	</div>

	<div class="card">
		<h3>Delete report</h3>
		<form method="post" action="${escapeHtml(basePrefix)}/reports/${report.id}/delete" class="actions">
			<label><input type="checkbox" name="confirm" value="yes" required> Permanently delete Report #${report.id} and its R2 tapes</label>
			<button type="submit" class="danger">Delete now</button>
		</form>
	</div>`;

	return adminLayout(`Report #${report.id}`, adminEmail, basePrefix, body);
}

const REPORT_ID_ROUTE = /^\/reports\/(\d+)(?:\/(update|delete|queue-replay))?$/;

export async function handleAdminRequest(
	request: Request,
	url: URL,
	pathname: string,
	basePrefix: string,
	env: Env,
	config: ServerConfig,
	nowUnix: number,
): Promise<Response> {
	const auth = await verifyAdminAccess(request, config, nowUnix);
	if (!auth.ok) {
		return new Response("Unauthorized", { status: 401 });
	}

	if (request.method === "POST" && !isSameOriginPost(request, url)) {
		return new Response("Forbidden (cross-origin POST rejected)", { status: 403 });
	}

	// GET / -> list reports
	if (request.method === "GET" && (pathname === "/" || pathname === "")) {
		const state = url.searchParams.get("state") ?? "";
		const source = url.searchParams.get("source") ?? "";
		const replayStatus = url.searchParams.get("replay_status") ?? "";
		const hasTapeRaw = url.searchParams.get("has_tape") ?? "";
		const hasTape = hasTapeRaw === "yes" || hasTapeRaw === "no" ? hasTapeRaw : "";
		const query = url.searchParams.get("q") ?? "";
		const sortRaw = url.searchParams.get("sort") ?? "newest";
		const sort = sortRaw === "oldest" || sortRaw === "state" ? sortRaw : "newest";

		const [items, stats, switches] = await Promise.all([
			listReports(env.DB, { state, source, replayStatus, hasTape, query, sort }),
			getDashboardStats(env.DB, nowUnix),
			getRuntimeSwitches(env.DB),
		]);

		const html = renderAdminList({
			items,
			basePrefix,
			adminEmail: auth.email,
			filters: { state, source, replayStatus, hasTape, query, sort },
			stats,
			switches,
			config,
		});
		return new Response(html, { status: 200, headers: htmlHeaders({ noIndex: true }) });
	}

	// POST /settings/switches -> toggle web/game intake kill switches
	if (request.method === "POST" && pathname === "/settings/switches") {
		const form = await request.formData();
		const webEnabled = form.get("web_reports_enabled") === "1";
		const gameEnabled = form.get("game_reports_enabled") === "1";
		await Promise.all([
			setRuntimeSwitch(env.DB, "web_reports_enabled", webEnabled, nowUnix),
			setRuntimeSwitch(env.DB, "game_reports_enabled", gameEnabled, nowUnix),
		]);
		return new Response(null, {
			status: 303,
			headers: { Location: basePrefix || "/" },
		});
	}

	const match = REPORT_ID_ROUTE.exec(pathname);
	if (!match) {
		return new Response("Not Found", { status: 404 });
	}
	const reportId = Number.parseInt(match[1], 10);
	const action = match[2];

	const report = await findReportById(env.DB, reportId);
	if (!report) {
		return new Response("Report Not Found", { status: 404 });
	}

	// GET /reports/:id -> detail view
	if (request.method === "GET" && !action) {
		const useLocalPrefix = basePrefix.length > 0;
		const [exactDuplicates, mergedChildren, cairnDownloadUrl, tailDownloadUrl] = await Promise.all([
			report.tape_sha256 ? findExactTapeDuplicates(env.DB, report.tape_sha256, report.id) : [],
			listMergedChildren(env.DB, report.id),
			report.tape_r2_key && env.DOWNLOAD_SIGNING_SECRET
				? buildSignedDownloadUrl({
						env,
						config,
						reportId: report.id,
						kind: "cairn",
						nowUnix,
						requestUrl: url,
						useLocalPrefix,
					})
				: null,
			report.tail_r2_key && env.DOWNLOAD_SIGNING_SECRET
				? buildSignedDownloadUrl({
						env,
						config,
						reportId: report.id,
						kind: "tail",
						nowUnix,
						requestUrl: url,
						useLocalPrefix,
					})
				: null,
		]);

		const html = renderAdminDetail({
			report,
			basePrefix,
			adminEmail: auth.email,
			cairnDownloadUrl,
			tailDownloadUrl,
			exactDuplicates,
			mergedChildren,
		});
		return new Response(html, { status: 200, headers: htmlHeaders({ noIndex: true }) });
	}

	// POST /reports/:id/update
	if (request.method === "POST" && action === "update") {
		const form = await request.formData();
		const stateValue = form.get("state");
		const stateRaw = typeof stateValue === "string" ? stateValue : "";
		if (!isReportState(stateRaw)) {
			return new Response("Invalid state", { status: 400 });
		}
		const fixedInVersion = sanitizeOptionalText(form.get("fixed_in_version"), 64);
		const dupRaw = sanitizeOptionalText(form.get("duplicate_of_id"), 16);
		let duplicateOfId: number | null = null;
		if (dupRaw) {
			const parsedDup = Number.parseInt(dupRaw, 10);
			if (!Number.isFinite(parsedDup) || parsedDup <= 0 || parsedDup === report.id) {
				return new Response("Invalid duplicate_of_id", { status: 400 });
			}
			const target = await findReportById(env.DB, parsedDup);
			if (!target) {
				return new Response("Target duplicate report not found", { status: 404 });
			}
			duplicateOfId = parsedDup;
		}
		const publicNote = sanitizeOptionalText(form.get("public_note"), 1000, { allowNewlines: true });
		const internalNote = sanitizeOptionalText(form.get("internal_note"), 4000, {
			allowNewlines: true,
		});

		await updateReportAdmin(env.DB, report, {
			state: stateRaw,
			fixedInVersion,
			duplicateOfId,
			publicNote,
			internalNote,
			nowUnix,
		});

		return new Response(null, {
			status: 303,
			headers: { Location: `${basePrefix}/reports/${report.id}` },
		});
	}

	// POST /reports/:id/queue-replay
	if (request.method === "POST" && action === "queue-replay") {
		await queueReportForReplay(env.DB, report.id, nowUnix);
		return new Response(null, {
			status: 303,
			headers: { Location: `${basePrefix}/reports/${report.id}` },
		});
	}

	// POST /reports/:id/delete
	if (request.method === "POST" && action === "delete") {
		const form = await request.formData();
		if (form.get("confirm") !== "yes") {
			return new Response("Confirmation required", { status: 400 });
		}
		await deleteReportAndObjects(env.DB, env.TAPES, report);
		return new Response(null, {
			status: 303,
			headers: { Location: basePrefix || "/" },
		});
	}

	return new Response("Method Not Allowed", { status: 405 });
}
