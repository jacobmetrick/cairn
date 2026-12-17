export type ReportSource = "web" | "game";

export type ReportState =
	| "new"
	| "investigating"
	| "fixed"
	| "closed_cant_repro"
	| "closed_not_ours"
	| "closed_duplicate"
	| "closed_spam";

export type ReplayStatus =
	| "none"
	| "queued"
	| "running"
	| "refused"
	| "cant_replay"
	| "clean"
	| "diverged"
	| "stuck"
	| "crashed"
	| "timeout";

export type AiStatus = "pending" | "done" | "failed" | "skipped";

export const REPORT_STATES: readonly ReportState[] = [
	"new",
	"investigating",
	"fixed",
	"closed_cant_repro",
	"closed_not_ours",
	"closed_duplicate",
	"closed_spam",
] as const;

export const CLOSED_STATES: ReadonlySet<ReportState> = new Set([
	"fixed",
	"closed_cant_repro",
	"closed_not_ours",
	"closed_duplicate",
	"closed_spam",
]);

export const REPLAY_TERMINAL_STATUSES: readonly ReplayStatus[] = [
	"refused",
	"cant_replay",
	"clean",
	"diverged",
	"stuck",
	"crashed",
	"timeout",
] as const;

export const STATE_LABELS: Record<ReportState, string> = {
	new: "New",
	investigating: "Looking into it",
	fixed: "Fixed",
	closed_cant_repro: "Closed (can't reproduce)",
	closed_not_ours: "Closed (not Cairn)",
	closed_duplicate: "Closed (duplicate)",
	closed_spam: "Closed (spam)",
};

export interface ReportRow {
	id: number;
	token_hash: string;
	source: ReportSource;
	state: ReportState;
	fixed_in_version: string | null;
	duplicate_of_id: number | null;
	description: string;
	contact: string | null;
	keep_for_testing: number;
	promoted_to_test_suite: number;
	game_version: string | null;
	recorder_version: string | null;
	playback_version: string | null;
	os: string | null;
	replay_outcome: string | null;
	seed: string | null;
	mods_json: string | null;
	tape_r2_key: string | null;
	tape_bytes: number;
	tape_sha256: string | null;
	tail_r2_key: string | null;
	tail_bytes: number;
	tail_sha256: string | null;
	public_note: string | null;
	internal_note: string | null;
	replay_status: ReplayStatus;
	replay_claimed_at: number | null;
	replay_finished_at: number | null;
	replay_summary: string | null;
	replay_detail_json: string | null;
	replay_cause_key: string | null;
	ai_status: AiStatus;
	ai_area: string | null;
	ai_urgency: string | null;
	ai_summary: string | null;
	ai_duplicate_of_id: number | null;
	ai_updated_at: number | null;
	created_at: number;
	updated_at: number;
	closed_at: number | null;
}

export interface ServerConfig {
	publicHost: string;
	adminHost: string;
	downloadHost: string;
	localDev: boolean;
	requireTurnstile: boolean;
	turnstileSiteKey: string;
	accessTeamDomain: string;
	accessAud: string;
	maxTapeBytes: number;
	maxTailBytes: number;
	maxReportsPerDay: number;
	maxGameReportsPerDay: number;
	maxReportsPerIpHour: number;
	maxReportsPerIpDay: number;
	maxStorageBytes: number;
	retentionClosedDays: number;
	retentionMaxDays: number;
}

function parsePositiveInt(raw: string | undefined, fallback: number): number {
	if (!raw) return fallback;
	const n = Number.parseInt(raw, 10);
	return Number.isFinite(n) && n > 0 ? n : fallback;
}

export function parseConfig(env: Env): ServerConfig {
	return {
		publicHost: env.PUBLIC_HOST.toLowerCase(),
		adminHost: env.ADMIN_HOST.toLowerCase(),
		downloadHost: env.DOWNLOAD_HOST.toLowerCase(),
		localDev: env.LOCAL_DEV === "true",
		requireTurnstile: env.REQUIRE_TURNSTILE === "true",
		turnstileSiteKey: env.TURNSTILE_SITE_KEY,
		accessTeamDomain: env.ACCESS_TEAM_DOMAIN,
		accessAud: env.ACCESS_AUD,
		maxTapeBytes: parsePositiveInt(env.MAX_TAPE_BYTES, 1_048_576),
		maxTailBytes: parsePositiveInt(env.MAX_TAIL_BYTES, 1_048_576),
		maxReportsPerDay: parsePositiveInt(env.MAX_REPORTS_PER_DAY, 500),
		maxGameReportsPerDay: parsePositiveInt(env.MAX_GAME_REPORTS_PER_DAY, 100),
		maxReportsPerIpHour: parsePositiveInt(env.MAX_REPORTS_PER_IP_HOUR, 5),
		maxReportsPerIpDay: parsePositiveInt(env.MAX_REPORTS_PER_IP_DAY, 15),
		maxStorageBytes: parsePositiveInt(env.MAX_STORAGE_BYTES, 5_368_709_120),
		retentionClosedDays: parsePositiveInt(env.RETENTION_CLOSED_DAYS, 90),
		retentionMaxDays: parsePositiveInt(env.RETENTION_MAX_DAYS, 365),
	};
}

export function isReportState(value: string): value is ReportState {
	return (REPORT_STATES as readonly string[]).includes(value);
}

export function isReplayTerminalStatus(value: string): value is ReplayStatus {
	return (REPLAY_TERMINAL_STATUSES as readonly string[]).includes(value);
}

export function formatStateLabel(state: ReportState, fixedInVersion: string | null): string {
	if (state === "fixed" && fixedInVersion) {
		return `Fixed in version ${fixedInVersion}`;
	}
	return STATE_LABELS[state];
}
