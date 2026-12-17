import {
	CLOSED_STATES,
	type ReplayStatus,
	type ReportRow,
	type ReportSource,
	type ReportState,
	type ServerConfig,
} from "./types.ts";
import { utcDayString, utcHourBucket } from "./security.ts";

export interface RuntimeSwitches {
	webReportsEnabled: boolean;
	gameReportsEnabled: boolean;
}

export async function getRuntimeSwitches(db: D1Database): Promise<RuntimeSwitches> {
	const result = await db
		.prepare(
			"SELECT key, value FROM settings WHERE key IN ('web_reports_enabled', 'game_reports_enabled')",
		)
		.all<{ key: string; value: string }>();
	let webReportsEnabled = true;
	let gameReportsEnabled = true;
	for (const row of result.results) {
		if (row.key === "web_reports_enabled") webReportsEnabled = row.value !== "0";
		if (row.key === "game_reports_enabled") gameReportsEnabled = row.value !== "0";
	}
	return { webReportsEnabled, gameReportsEnabled };
}

export async function setRuntimeSwitch(
	db: D1Database,
	key: "web_reports_enabled" | "game_reports_enabled",
	enabled: boolean,
	nowUnix: number,
): Promise<void> {
	await db
		.prepare(
			"INSERT INTO settings (key, value, updated_at) VALUES (?1, ?2, ?3) ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at",
		)
		.bind(key, enabled ? "1" : "0", nowUnix)
		.run();
}

export async function getTotalStorageBytes(db: D1Database): Promise<number> {
	const row = await db
		.prepare("SELECT COALESCE(SUM(tape_bytes + tail_bytes), 0) AS total FROM reports")
		.first<{ total: number }>();
	return row?.total ?? 0;
}

export type RateLimitDecision =
	| { allowed: true }
	| { allowed: false; reason: "ip_hourly" | "ip_daily" | "global_daily" | "game_daily" };

async function getBucketCount(db: D1Database, bucket: string): Promise<number> {
	const row = await db
		.prepare("SELECT count FROM rate_limits WHERE bucket = ?1")
		.bind(bucket)
		.first<{ count: number }>();
	return row?.count ?? 0;
}

export async function checkRateLimits(
	db: D1Database,
	config: ServerConfig,
	source: ReportSource,
	ipHash: string,
	nowUnix: number,
): Promise<RateLimitDecision> {
	const day = utcDayString(nowUnix);
	const hour = utcHourBucket(nowUnix);

	const [ipHourly, ipDaily, globalDaily, gameDaily] = await Promise.all([
		getBucketCount(db, `ip_h:${hour}:${ipHash}`),
		getBucketCount(db, `ip_d:${day}:${ipHash}`),
		getBucketCount(db, `global_d:${day}`),
		source === "game" ? getBucketCount(db, `game_d:${day}`) : Promise.resolve(0),
	]);

	if (globalDaily >= config.maxReportsPerDay) {
		return { allowed: false, reason: "global_daily" };
	}
	if (source === "game" && gameDaily >= config.maxGameReportsPerDay) {
		return { allowed: false, reason: "game_daily" };
	}
	if (ipHourly >= config.maxReportsPerIpHour) {
		return { allowed: false, reason: "ip_hourly" };
	}
	if (ipDaily >= config.maxReportsPerIpDay) {
		return { allowed: false, reason: "ip_daily" };
	}
	return { allowed: true };
}

export async function recordRateLimitHit(
	db: D1Database,
	source: ReportSource,
	ipHash: string,
	nowUnix: number,
): Promise<void> {
	const day = utcDayString(nowUnix);
	const hour = utcHourBucket(nowUnix);
	const buckets = [`ip_h:${hour}:${ipHash}`, `ip_d:${day}:${ipHash}`, `global_d:${day}`];
	if (source === "game") {
		buckets.push(`game_d:${day}`);
	}

	const stmt = db.prepare(
		"INSERT INTO rate_limits (bucket, day, count) VALUES (?1, ?2, 1) ON CONFLICT(bucket) DO UPDATE SET count = count + 1",
	);
	await db.batch(buckets.map((bucket) => stmt.bind(bucket, day)));
}

export interface NewReportInput {
	tokenHash: string;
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
	tapeR2Key: string | null;
	tapeBytes: number;
	tapeSha256: string | null;
	tailR2Key: string | null;
	tailBytes: number;
	tailSha256: string | null;
	nowUnix: number;
}

export async function insertReport(db: D1Database, input: NewReportInput): Promise<number> {
	const replayStatus: ReplayStatus = input.tapeR2Key ? "queued" : "none";
	const row = await db
		.prepare(
			`INSERT INTO reports (
				token_hash, source, state, description, contact, keep_for_testing,
				game_version, recorder_version, playback_version, os, replay_outcome, seed, mods_json,
				tape_r2_key, tape_bytes, tape_sha256, tail_r2_key, tail_bytes, tail_sha256,
				replay_status, created_at, updated_at
			) VALUES (
				?1, ?2, 'new', ?3, ?4, ?5,
				?6, ?7, ?8, ?9, ?10, ?11, ?12,
				?13, ?14, ?15, ?16, ?17, ?18,
				?19, ?20, ?20
			) RETURNING id`,
		)
		.bind(
			input.tokenHash,
			input.source,
			input.description,
			input.contact,
			input.keepForTesting ? 1 : 0,
			input.gameVersion,
			input.recorderVersion,
			input.playbackVersion,
			input.os,
			input.replayOutcome,
			input.seed,
			input.modsJson,
			input.tapeR2Key,
			input.tapeBytes,
			input.tapeSha256,
			input.tailR2Key,
			input.tailBytes,
			input.tailSha256,
			replayStatus,
			input.nowUnix,
		)
		.first<{ id: number }>();

	if (!row) {
		throw new Error("Failed to insert report");
	}
	return row.id;
}

export async function findReportByTokenHash(
	db: D1Database,
	tokenHash: string,
): Promise<ReportRow | null> {
	return db
		.prepare("SELECT * FROM reports WHERE token_hash = ?1")
		.bind(tokenHash)
		.first<ReportRow>();
}

export async function findReportById(db: D1Database, id: number): Promise<ReportRow | null> {
	return db.prepare("SELECT * FROM reports WHERE id = ?1").bind(id).first<ReportRow>();
}

export async function deleteReportAndObjects(
	db: D1Database,
	tapes: R2Bucket,
	report: Pick<ReportRow, "id" | "tape_r2_key" | "tail_r2_key">,
): Promise<void> {
	const r2Keys: string[] = [];
	if (report.tape_r2_key) r2Keys.push(report.tape_r2_key);
	if (report.tail_r2_key) r2Keys.push(report.tail_r2_key);

	if (r2Keys.length > 0) {
		await tapes.delete(r2Keys);
	}
	await db.prepare("DELETE FROM reports WHERE id = ?1").bind(report.id).run();
}

export interface ListReportsFilter {
	state?: string;
	source?: string;
	replayStatus?: string;
	hasTape?: "yes" | "no" | "";
	query?: string;
	sort?: "newest" | "oldest" | "state";
	limit?: number;
	offset?: number;
}

export interface ReportListItem extends ReportRow {
	same_cause_count: number;
	merged_count: number;
}

export async function listReports(
	db: D1Database,
	filter: ListReportsFilter,
): Promise<ReportListItem[]> {
	const conditions: string[] = [];
	const params: unknown[] = [];

	if (filter.state) {
		params.push(filter.state);
		conditions.push(`r.state = ?${params.length}`);
	}
	if (filter.source === "web" || filter.source === "game") {
		params.push(filter.source);
		conditions.push(`r.source = ?${params.length}`);
	}
	if (filter.replayStatus) {
		params.push(filter.replayStatus);
		conditions.push(`r.replay_status = ?${params.length}`);
	}
	if (filter.hasTape === "yes") {
		conditions.push("r.tape_r2_key IS NOT NULL");
	} else if (filter.hasTape === "no") {
		conditions.push("r.tape_r2_key IS NULL");
	}
	if (filter.query && filter.query.trim().length > 0) {
		const q = filter.query.trim();
		const asNum = Number.parseInt(q, 10);
		if (Number.isFinite(asNum) && String(asNum) === q) {
			params.push(asNum);
			conditions.push(`r.id = ?${params.length}`);
		} else {
			const like = `%${q}%`;
			params.push(like);
			const p = params.length;
			conditions.push(
				`(r.seed LIKE ?${p} OR r.game_version LIKE ?${p} OR r.description LIKE ?${p} OR r.ai_summary LIKE ?${p} OR r.replay_summary LIKE ?${p})`,
			);
		}
	}

	const whereClause = conditions.length > 0 ? `WHERE ${conditions.join(" AND ")}` : "";
	let orderBy = "ORDER BY r.created_at DESC, r.id DESC";
	if (filter.sort === "oldest") {
		orderBy = "ORDER BY r.created_at ASC, r.id ASC";
	} else if (filter.sort === "state") {
		orderBy = "ORDER BY r.state ASC, r.created_at DESC";
	}

	const limit = Math.min(Math.max(filter.limit ?? 50, 1), 200);
	const offset = Math.max(filter.offset ?? 0, 0);
	params.push(limit, offset);

	const sql = `
		SELECT
			r.*,
			COALESCE((
				SELECT COUNT(*) FROM reports r2
				WHERE r.replay_cause_key IS NOT NULL AND r2.replay_cause_key = r.replay_cause_key
			), 0) AS same_cause_count,
			COALESCE((
				SELECT COUNT(*) FROM reports r3
				WHERE r3.duplicate_of_id = r.id
			), 0) AS merged_count
		FROM reports r
		${whereClause}
		${orderBy}
		LIMIT ?${params.length - 1} OFFSET ?${params.length}
	`;

	const result = await db
		.prepare(sql)
		.bind(...params)
		.all<ReportListItem>();
	return result.results;
}

export interface AdminReportUpdate {
	state: ReportState;
	fixedInVersion: string | null;
	duplicateOfId: number | null;
	publicNote: string | null;
	internalNote: string | null;
	nowUnix: number;
}

export async function updateReportAdmin(
	db: D1Database,
	existing: ReportRow,
	update: AdminReportUpdate,
): Promise<void> {
	const isClosing = CLOSED_STATES.has(update.state);
	const closedAt = isClosing ? (existing.closed_at ?? update.nowUnix) : null;
	const fixedInVersion = update.state === "fixed" ? update.fixedInVersion : null;
	const duplicateOfId =
		update.duplicateOfId !== null && update.duplicateOfId !== existing.id
			? update.duplicateOfId
			: null;

	await db
		.prepare(
			`UPDATE reports SET
				state = ?1,
				fixed_in_version = ?2,
				duplicate_of_id = ?3,
				public_note = ?4,
				internal_note = ?5,
				closed_at = ?6,
				updated_at = ?7
			WHERE id = ?8`,
		)
		.bind(
			update.state,
			fixedInVersion,
			duplicateOfId,
			update.publicNote,
			update.internalNote,
			closedAt,
			update.nowUnix,
			existing.id,
		)
		.run();
}

export async function queueReportForReplay(
	db: D1Database,
	reportId: number,
	nowUnix: number,
): Promise<boolean> {
	const result = await db
		.prepare(
			`UPDATE reports
			SET replay_status = 'queued', replay_claimed_at = NULL, updated_at = ?1
			WHERE id = ?2 AND tape_r2_key IS NOT NULL`,
		)
		.bind(nowUnix, reportId)
		.run();
	return (result.meta.changes ?? 0) > 0;
}

export async function findExactTapeDuplicates(
	db: D1Database,
	tapeSha256: string,
	excludeId: number,
): Promise<Array<Pick<ReportRow, "id" | "state" | "created_at">>> {
	const result = await db
		.prepare(
			"SELECT id, state, created_at FROM reports WHERE tape_sha256 = ?1 AND id != ?2 ORDER BY id ASC LIMIT 25",
		)
		.bind(tapeSha256, excludeId)
		.all<Pick<ReportRow, "id" | "state" | "created_at">>();
	return result.results;
}

export async function listMergedChildren(
	db: D1Database,
	canonicalId: number,
): Promise<Array<Pick<ReportRow, "id" | "created_at" | "source">>> {
	const result = await db
		.prepare(
			"SELECT id, created_at, source FROM reports WHERE duplicate_of_id = ?1 ORDER BY id ASC LIMIT 50",
		)
		.bind(canonicalId)
		.all<Pick<ReportRow, "id" | "created_at" | "source">>();
	return result.results;
}

export interface DashboardStats {
	totalReports: number;
	openReports: number;
	queuedReplays: number;
	totalStorageBytes: number;
	todayGlobalCount: number;
	todayGameCount: number;
}

export async function getDashboardStats(db: D1Database, nowUnix: number): Promise<DashboardStats> {
	const day = utcDayString(nowUnix);
	const [counts, todayGlobal, todayGame] = await Promise.all([
		db
			.prepare(
				`SELECT
					COUNT(*) AS total,
					SUM(CASE WHEN state IN ('new', 'investigating') THEN 1 ELSE 0 END) AS open_count,
					SUM(CASE WHEN replay_status = 'queued' THEN 1 ELSE 0 END) AS queued_count,
					COALESCE(SUM(tape_bytes + tail_bytes), 0) AS total_bytes
				FROM reports`,
			)
			.first<{
				total: number;
				open_count: number | null;
				queued_count: number | null;
				total_bytes: number;
			}>(),
		getBucketCount(db, `global_d:${day}`),
		getBucketCount(db, `game_d:${day}`),
	]);

	return {
		totalReports: counts?.total ?? 0,
		openReports: counts?.open_count ?? 0,
		queuedReplays: counts?.queued_count ?? 0,
		totalStorageBytes: counts?.total_bytes ?? 0,
		todayGlobalCount: todayGlobal,
		todayGameCount: todayGame,
	};
}

export interface ClaimedReplayJob {
	id: number;
	tape_r2_key: string;
	tape_bytes: number;
	tape_sha256: string | null;
	tail_r2_key: string | null;
	tail_bytes: number;
	tail_sha256: string | null;
	game_version: string | null;
	recorder_version: string | null;
	playback_version: string | null;
	os: string | null;
}

/**
 * Atomically claim the oldest queued (or stale running > 30 min) report for the sealed VM.
 * Never returns description or contact.
 */
export async function claimNextQueuedReplay(
	db: D1Database,
	nowUnix: number,
): Promise<ClaimedReplayJob | null> {
	const staleCutoff = nowUnix - 1800;
	const candidate = await db
		.prepare(
			`SELECT id FROM reports
			WHERE tape_r2_key IS NOT NULL
			  AND (
			    replay_status = 'queued'
			    OR (replay_status = 'running' AND replay_claimed_at IS NOT NULL AND replay_claimed_at < ?1)
			  )
			ORDER BY created_at ASC, id ASC
			LIMIT 1`,
		)
		.bind(staleCutoff)
		.first<{ id: number }>();

	if (!candidate) return null;

	const claimed = await db
		.prepare(
			`UPDATE reports
			SET replay_status = 'running', replay_claimed_at = ?1, updated_at = ?1
			WHERE id = ?2
			  AND (
			    replay_status = 'queued'
			    OR (replay_status = 'running' AND replay_claimed_at IS NOT NULL AND replay_claimed_at < ?3)
			  )
			RETURNING id, tape_r2_key, tape_bytes, tape_sha256, tail_r2_key, tail_bytes, tail_sha256,
			          game_version, recorder_version, playback_version, os`,
		)
		.bind(nowUnix, candidate.id, staleCutoff)
		.first<ClaimedReplayJob>();

	return claimed ?? null;
}

export async function recordReplayResult(
	db: D1Database,
	params: {
		reportId: number;
		status: ReplayStatus;
		summary: string | null;
		detailJson: string | null;
		causeKey: string | null;
		nowUnix: number;
	},
): Promise<boolean> {
	const result = await db
		.prepare(
			`UPDATE reports
			SET replay_status = ?1,
			    replay_finished_at = ?2,
			    replay_summary = ?3,
			    replay_detail_json = ?4,
			    replay_cause_key = ?5,
			    updated_at = ?2
			WHERE id = ?6`,
		)
		.bind(
			params.status,
			params.nowUnix,
			params.summary,
			params.detailJson,
			params.causeKey,
			params.reportId,
		)
		.run();
	return (result.meta.changes ?? 0) > 0;
}

export interface RetentionCleanupSummary {
	deletedReports: number;
	deletedR2Objects: number;
	deletedRateLimitRows: number;
}

/**
 * Daily retention job (reports-and-sharing.md §5.3):
 * - Delete reports closed more than `retentionClosedDays` (90) days ago
 * - Delete reports created more than `retentionMaxDays` (365) days ago
 * - Delete rate-limit rows older than yesterday (UTC)
 */
export async function runRetentionCleanup(
	db: D1Database,
	tapes: R2Bucket,
	config: ServerConfig,
	nowUnix: number,
): Promise<RetentionCleanupSummary> {
	const closedCutoff = nowUnix - config.retentionClosedDays * 86_400;
	const maxCutoff = nowUnix - config.retentionMaxDays * 86_400;

	const expired = await db
		.prepare(
			`SELECT id, tape_r2_key, tail_r2_key
			FROM reports
			WHERE (closed_at IS NOT NULL AND closed_at <= ?1)
			   OR created_at <= ?2
			LIMIT 200`,
		)
		.bind(closedCutoff, maxCutoff)
		.all<Pick<ReportRow, "id" | "tape_r2_key" | "tail_r2_key">>();

	const r2Keys: string[] = [];
	for (const row of expired.results) {
		if (row.tape_r2_key) r2Keys.push(row.tape_r2_key);
		if (row.tail_r2_key) r2Keys.push(row.tail_r2_key);
	}

	if (r2Keys.length > 0) {
		await tapes.delete(r2Keys);
	}

	if (expired.results.length > 0) {
		const deleteStmt = db.prepare("DELETE FROM reports WHERE id = ?1");
		await db.batch(expired.results.map((r) => deleteStmt.bind(r.id)));
	}

	// Keep today and yesterday for rate-limit accounting; purge anything older.
	const yesterdayDay = utcDayString(nowUnix - 86_400);
	const rlResult = await db
		.prepare("DELETE FROM rate_limits WHERE day < ?1")
		.bind(yesterdayDay)
		.run();

	return {
		deletedReports: expired.results.length,
		deletedR2Objects: r2Keys.length,
		deletedRateLimitRows: rlResult.meta.changes ?? 0,
	};
}
