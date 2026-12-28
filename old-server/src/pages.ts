import { escapeHtml } from "./security.ts";
import { formatStateLabel, type ReportRow, type ServerConfig } from "./types.ts";
import { TURNSTILE_ACTION } from "./turnstile.ts";

const BASE_CSS = `
:root { color-scheme: light dark; }
body {
	font-family: system-ui, -apple-system, Segoe UI, Roboto, sans-serif;
	line-height: 1.5;
	max-width: 740px;
	margin: 2rem auto;
	padding: 0 1rem;
}
header { border-bottom: 1px solid color-mix(in srgb, currentColor 20%, transparent); margin-bottom: 1.5rem; padding-bottom: 0.75rem; }
header h1 { margin: 0 0 0.25rem 0; font-size: 1.5rem; }
header p { margin: 0; font-size: 0.9rem; opacity: 0.8; }
nav { margin-top: 0.5rem; font-size: 0.9rem; }
nav a { margin-right: 1rem; }
.notice, .error, .card {
	border: 1px solid color-mix(in srgb, currentColor 22%, transparent);
	border-radius: 6px;
	padding: 1rem;
	margin: 1rem 0;
}
.error { border-color: #c0392b; }
label { display: block; font-weight: 600; margin-top: 1rem; }
label.inline { font-weight: 400; display: flex; gap: 0.5rem; align-items: flex-start; }
.hint { font-size: 0.88rem; opacity: 0.8; margin: 0.2rem 0 0.4rem 0; }
textarea, input[type="text"], input[type="file"], select {
	width: 100%;
	box-sizing: border-box;
	font: inherit;
	padding: 0.5rem;
	border: 1px solid color-mix(in srgb, currentColor 30%, transparent);
	border-radius: 4px;
}
textarea { min-height: 8rem; resize: vertical; }
button {
	margin-top: 1rem;
	padding: 0.55rem 1.1rem;
	font: inherit;
	font-weight: 600;
	cursor: pointer;
	border-radius: 4px;
	border: 1px solid color-mix(in srgb, currentColor 35%, transparent);
}
button.danger { border-color: #c0392b; color: #c0392b; }
pre.plain {
	white-space: pre-wrap;
	word-break: break-word;
	font-family: inherit;
	margin: 0.5rem 0;
}
dl { display: grid; grid-template-columns: max-content 1fr; gap: 0.35rem 1rem; }
dt { font-weight: 600; }
dd { margin: 0; }
footer { margin-top: 2.5rem; padding-top: 1rem; border-top: 1px solid color-mix(in srgb, currentColor 20%, transparent); font-size: 0.85rem; opacity: 0.8; }
`;

function layout(title: string, body: string, headExtra = ""): string {
	return `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="referrer" content="no-referrer">
<title>${escapeHtml(title)} — Cairn Bug Reports</title>
<style>${BASE_CSS}</style>
${headExtra}
</head>
<body>
<header>
	<h1>Cairn Bug Reports</h1>
	<p>Unofficial replay mods for Slay the Spire 2 — not affiliated with or endorsed by Mega Crit.</p>
	<nav>
		<a href="/">Send a report</a>
		<a href="/privacy">Privacy</a>
	</nav>
</header>
<main>
${body}
</main>
<footer>
	<p>Cairn is an unofficial community mod project, not made by or associated with Mega Crit.</p>
</footer>
</body>
</html>`;
}

export function formatBytes(bytes: number): string {
	if (bytes < 1024) return `${bytes} B`;
	if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KiB`;
	return `${(bytes / (1024 * 1024)).toFixed(2)} MiB`;
}

export function formatUtcDate(unixSeconds: number): string {
	return new Date(unixSeconds * 1000).toISOString().replace("T", " ").slice(0, 19) + " UTC";
}

export function renderReportFormPage(params: {
	config: ServerConfig;
	paused: boolean;
	errorMessage?: string;
	draftDescription?: string;
	draftContact?: string;
	draftKeepForTesting?: boolean;
}): string {
	const { config, paused, errorMessage } = params;
	const useTurnstile = config.requireTurnstile && config.turnstileSiteKey.length > 0;
	const headExtra = useTurnstile
		? '<script src="https://challenges.cloudflare.com/turnstile/v0/api.js" async defer></script>'
		: "";

	if (paused) {
		return layout(
			"Reports Paused",
			`<div class="notice">
				<h2>Reports are paused</h2>
				<p>Bug reports are temporarily paused right now. Please try again later.</p>
			</div>`,
		);
	}

	const maxTapeLabel = formatBytes(config.maxTapeBytes);
	const errorHtml = errorMessage
		? `<div class="error" role="alert"><strong>Could not submit report:</strong> ${escapeHtml(errorMessage)}</div>`
		: "";

	const turnstileHtml = useTurnstile
		? `<div style="margin-top: 1rem;">
				<div class="cf-turnstile" data-sitekey="${escapeHtml(config.turnstileSiteKey)}" data-action="${TURNSTILE_ACTION}"></div>
			</div>`
		: "";

	const body = `
	${errorHtml}
	<form action="/api/reports" method="post" enctype="multipart/form-data">
		<input type="hidden" name="source" value="web">

		<label for="description">What went wrong (required)</label>
		<p class="hint">Up to 4,000 characters. Please leave out names and other personal details.</p>
		<textarea id="description" name="description" maxlength="4000" required>${escapeHtml(params.draftDescription ?? "")}</textarea>

		<label for="contact">Contact (optional)</label>
		<p class="hint">Only to ask you about this report. Deleted with it. Never sent to any AI service.</p>
		<input id="contact" name="contact" type="text" maxlength="200" value="${escapeHtml(params.draftContact ?? "")}" placeholder="e.g. Discord handle or email">

		<label for="tape">Attach tape file (.cairn, optional)</label>
		<p class="hint">Up to ${escapeHtml(maxTapeLabel)}. Text-only reports are fine too.</p>
		<input id="tape" name="tape" type="file" accept=".cairn">

		<label for="tail">Attach tail sidecar (.cairn.tail, optional)</label>
		<p class="hint">Only needed for a run cut short (in progress or crashed). Requires the matching .cairn file above. Up to ${escapeHtml(formatBytes(config.maxTailBytes))}.</p>
		<input id="tail" name="tail" type="file" accept=".tail">

		<details style="margin-top: 1rem;">
			<summary>Optional version details (helpful if not attaching a tape)</summary>
			<label for="game_version">Game version</label>
			<input id="game_version" name="game_version" type="text" maxlength="64" placeholder="e.g. 0.115.0">

			<label for="recorder_version">Cairn Recorder version</label>
			<input id="recorder_version" name="recorder_version" type="text" maxlength="64" placeholder="e.g. 1.24.0">

			<label for="playback_version">Cairn Playback version</label>
			<input id="playback_version" name="playback_version" type="text" maxlength="64" placeholder="e.g. 0.46.2">

			<label for="os">Operating system</label>
			<input id="os" name="os" type="text" maxlength="64" placeholder="e.g. Windows 11, macOS, Linux">
		</details>

		<div class="notice">
			<strong>What will be sent</strong>
			<p>If you attach a tape, it holds the whole run with every player's actions (teammates' included), the mod list with versions, some mod settings, dates and play times, map drawings, and the game version and system.</p>
			<p>Nothing in a current Cairn tape names you or your teammates on Steam. Stored by Cairn (not Mega Crit), deleted ${config.retentionClosedDays} days after the report is closed (at most ${config.retentionMaxDays} days after arrival). When AI triage is enabled, an AI service reads the report text — never the contact field. See <a href="/privacy">Privacy</a>.</p>
		</div>

		<label class="inline">
			<input type="checkbox" name="keep_for_testing" value="1"${params.draftKeepForTesting ? " checked" : ""}>
			<span>You may keep this tape (without my report text or contact) to test future versions of Cairn. Note: once copied to our private test suite, it can no longer be removed with the delete link.</span>
		</label>

		${turnstileHtml}

		<button type="submit">Send report</button>
	</form>`;

	return layout("Report a problem", body, headExtra);
}

export function renderStatusPage(params: {
	report: ReportRow;
	canonical: ReportRow | null;
	token: string;
	privateUrl: string;
	justSubmitted: boolean;
	config: ServerConfig;
}): string {
	const { report, canonical, token, privateUrl, justSubmitted, config } = params;
	const effective = canonical ?? report;
	const stateText = formatStateLabel(effective.state, effective.fixed_in_version);
	const publicNote = effective.public_note ?? report.public_note;

	const banner = justSubmitted
		? `<div class="notice">
				<strong>Report #${report.id} sent.</strong>
				<p>Bookmark or copy this private link — it is the only key to check your report's status or delete it:</p>
				<input type="text" readonly value="${escapeHtml(privateUrl)}" aria-label="Private report link">
			</div>`
		: `<div class="notice">
				<p>This is your private link for <strong>Report #${report.id}</strong>. Keep it somewhere safe if you want to check back or delete the report later.</p>
			</div>`;

	const attachmentSummary = report.tape_r2_key
		? `${formatBytes(report.tape_bytes)}${report.tail_r2_key ? ` + tail (${formatBytes(report.tail_bytes)})` : ""}`
		: "None (text only)";

	const noteHtml = publicNote
		? `<div class="card"><strong>Note from developer</strong><pre class="plain">${escapeHtml(publicNote)}</pre></div>`
		: "";

	const promotedHtml = report.promoted_to_test_suite
		? `<p class="hint">Because you opted in, this tape was copied into Cairn's private test suite (without your text or contact). Deleting this report removes your report text, contact, and uploaded copy from the server, but cannot remove the anonymized test tape.</p>`
		: "";

	const body = `
	${banner}
	<div class="card">
		<h2>Report #${report.id}</h2>
		<dl>
			<dt>Status</dt><dd>${escapeHtml(stateText)}</dd>
			<dt>Submitted</dt><dd>${escapeHtml(formatUtcDate(report.created_at))}</dd>
			<dt>Tape attached</dt><dd>${escapeHtml(attachmentSummary)}</dd>
			<dt>Keep for testing</dt><dd>${report.keep_for_testing ? "Yes (opted in)" : "No"}</dd>
		</dl>
		${noteHtml}
	</div>

	<div class="card">
		<h3>Delete this report</h3>
		<p>You can delete this report at any time. Deleting removes your report text, optional contact, and any attached tape from our server immediately. Otherwise it is deleted automatically ${config.retentionClosedDays} days after closing (at most ${config.retentionMaxDays} days after arrival).</p>
		${promotedHtml}
		<form action="/r/delete" method="post">
			<input type="hidden" name="token" value="${escapeHtml(token)}">
			<label class="inline">
				<input type="checkbox" name="confirm" value="yes" required>
				<span>Permanently delete Report #${report.id} now</span>
			</label>
			<button type="submit" class="danger">Delete report</button>
		</form>
	</div>`;

	return layout(`Report #${report.id}`, body);
}

export function renderDeletedPage(reportId: number): string {
	return layout(
		"Report Deleted",
		`<div class="card">
			<h2>Report #${reportId} deleted</h2>
			<p>Your report text, optional contact, and any attached tape files have been deleted from our server.</p>
			<p><a href="/">Back to bug reports</a></p>
		</div>`,
	);
}

export function renderPrivacyPage(config: ServerConfig): string {
	const body = `
	<h2>Privacy</h2>
	<p>Cairn is an unofficial community mod project for Slay the Spire 2, operated by the Cairn developer (not Mega Crit).</p>

	<h3>What we collect</h3>
	<ul>
		<li><strong>What you type:</strong> your description of the problem and an optional contact field so we can follow up with you.</li>
		<li><strong>Optional tape files (<code>.cairn</code> and <code>.cairn.tail</code>):</strong> if you attach a run, it holds every player's actions in that run (teammates' included), mod list and versions, filtered mod settings, dates and play times, map drawings, and game/system info. Current Cairn tapes use stand-in numbers (1, 2, 3...) instead of Steam IDs and do not store Steam profile names.</li>
		<li><strong>Abuse prevention:</strong> we compute a daily-rotating cryptographic hash of your IP address to enforce rate limits and delete those counters the next day. Cloudflare itself sees your IP address as the network host.</li>
	</ul>

	<h3>Why we collect it &amp; who sees it</h3>
	<ul>
		<li>Reports are used strictly to diagnose and fix bugs in Cairn Recorder and Cairn Playback.</li>
		<li><strong>Cloudflare</strong> hosts the web pages, database, and private tape storage.</li>
		<li><strong>AI triage (optional, when enabled):</strong> report descriptions and automated replay summaries may be sent to Anthropic's API solely to categorize reports and flag likely duplicates. Your optional contact field is <strong>never</strong> sent to any AI service. Per Anthropic's API policy, inputs are deleted within 30 days by default and not used for training.</li>
		<li>Strangers' tapes are only replayed inside an isolated, offline virtual machine that resets after every tape.</li>
	</ul>

	<h3>Retention &amp; deletion</h3>
	<ul>
		<li><strong>Immediate deletion:</strong> every report gives you a private link with a Delete button that removes the report text, contact, and tape from our server immediately.</li>
		<li><strong>Automatic deletion:</strong> reports are deleted automatically ${config.retentionClosedDays} days after closing, and at most ${config.retentionMaxDays} days after submission.</li>
		<li><strong>Keep for testing (opt-in only):</strong> if you explicitly tick the opt-in box, we may copy the tape (without your text or contact) to our private regression test suite. Once copied there, the delete link can no longer remove that copy.</li>
		<li><strong>Teammates or lost links:</strong> if you lost your private link or are a teammate in a reported co-op run and want it deleted, contact the Cairn developer at ${escapeHtml(config.privacyContact || "(contact not set)")} with the report number or the run's seed and date. Deletion requests are handled within 30 days.</li>
	</ul>`;

	return layout("Privacy", body);
}

export function renderErrorPage(title: string, message: string): string {
	return layout(
		title,
		`<div class="error">
			<h2>${escapeHtml(title)}</h2>
			<p>${escapeHtml(message)}</p>
			<p><a href="/">Back to bug reports</a></p>
		</div>`,
	);
}
