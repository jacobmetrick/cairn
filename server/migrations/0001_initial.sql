-- Cairn Bug Report Server (Phase 2 schema, ready for Phases 3-5)
-- Never stores raw private tokens or raw IP addresses.
-- Tapes are stored opaque in private R2 under random UUID keys.

CREATE TABLE IF NOT EXISTS reports (
	id INTEGER PRIMARY KEY AUTOINCREMENT,
	token_hash TEXT NOT NULL UNIQUE,
	source TEXT NOT NULL CHECK (source IN ('web', 'game')),
	state TEXT NOT NULL DEFAULT 'new' CHECK (
		state IN (
			'new',
			'investigating',
			'fixed',
			'closed_cant_repro',
			'closed_not_ours',
			'closed_duplicate',
			'closed_spam'
		)
	),
	fixed_in_version TEXT,
	duplicate_of_id INTEGER REFERENCES reports(id) ON DELETE SET NULL,

	-- Reporter-supplied text (plain text only, sanitized on ingest)
	description TEXT NOT NULL,
	contact TEXT,
	keep_for_testing INTEGER NOT NULL DEFAULT 0 CHECK (keep_for_testing IN (0, 1)),
	promoted_to_test_suite INTEGER NOT NULL DEFAULT 0 CHECK (promoted_to_test_suite IN (0, 1)),

	-- Optional run/environment metadata (display/filter only; never trusted by Playback)
	game_version TEXT,
	recorder_version TEXT,
	playback_version TEXT,
	os TEXT,
	replay_outcome TEXT,
	seed TEXT,
	mods_json TEXT,

	-- Opaque R2 attachment metadata (server never unpacks tapes)
	tape_r2_key TEXT,
	tape_bytes INTEGER NOT NULL DEFAULT 0,
	tape_sha256 TEXT,
	tail_r2_key TEXT,
	tail_bytes INTEGER NOT NULL DEFAULT 0,
	tail_sha256 TEXT,

	-- Developer notes
	public_note TEXT,
	internal_note TEXT,

	-- Phase 4: Sealed VM replay results (solomon)
	replay_status TEXT NOT NULL DEFAULT 'none' CHECK (
		replay_status IN (
			'none',
			'queued',
			'running',
			'refused',
			'cant_replay',
			'clean',
			'diverged',
			'stuck',
			'crashed',
			'timeout'
		)
	),
	replay_claimed_at INTEGER,
	replay_finished_at INTEGER,
	replay_summary TEXT,
	replay_detail_json TEXT,
	replay_cause_key TEXT,

	-- Phase 5: AI triage suggestion (read-only suggestion; AI never receives `contact`)
	ai_status TEXT NOT NULL DEFAULT 'pending' CHECK (
		ai_status IN ('pending', 'done', 'failed', 'skipped')
	),
	ai_area TEXT,
	ai_urgency TEXT,
	ai_summary TEXT,
	ai_duplicate_of_id INTEGER,
	ai_updated_at INTEGER,

	-- Timestamps (Unix epoch seconds)
	created_at INTEGER NOT NULL,
	updated_at INTEGER NOT NULL,
	closed_at INTEGER
);

CREATE INDEX IF NOT EXISTS idx_reports_state_created
	ON reports (state, created_at DESC);

CREATE INDEX IF NOT EXISTS idx_reports_tape_sha256
	ON reports (tape_sha256)
	WHERE tape_sha256 IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_reports_seed
	ON reports (seed)
	WHERE seed IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_reports_replay_status
	ON reports (replay_status, created_at ASC);

CREATE INDEX IF NOT EXISTS idx_reports_duplicate_of
	ON reports (duplicate_of_id)
	WHERE duplicate_of_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_reports_retention
	ON reports (closed_at, created_at);

-- Ephemeral daily rate-limit and cap counters (purged daily by retention cron)
CREATE TABLE IF NOT EXISTS rate_limits (
	bucket TEXT PRIMARY KEY,
	day TEXT NOT NULL,
	count INTEGER NOT NULL DEFAULT 0
);

CREATE INDEX IF NOT EXISTS idx_rate_limits_day
	ON rate_limits (day);

-- Runtime switches (e.g. pause web/game submissions without redeploying)
CREATE TABLE IF NOT EXISTS settings (
	key TEXT PRIMARY KEY,
	value TEXT NOT NULL,
	updated_at INTEGER NOT NULL
);
