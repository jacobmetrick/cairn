-- Cairn Server, proposed database for version 1 (and links for 1.1). Explained in ../claude-server-database-1.md.
-- A design document: the real tables come from EF Core's migrations, which are checked against this.
-- To remove a user, delete their runs, then their tokens, then the user: the rest goes with them. Deleting only the user is refused.
-- Hashes are bytea (32 bytes), times are timestamptz, IDs are uuid made by the server.

-- One row.
create table server_state (
    only_row    boolean primary key default true check (only_row),
    server_id   uuid not null,                          -- the restore command sets a new one
    cleanup_paused_until timestamptz                    -- set during a backup
);

-- ---- Users and sign-in ----

create table users (
    user_id        uuid primary key,
    issuer         text not null,                       -- the provider's address
    subject        text not null,                       -- the permanent ID there
    display_name   text not null,
    is_admin       boolean not null default false,      -- as of the last sign-in
    blocked        boolean not null default false,
    limit_bytes    bigint check (limit_bytes >= 0),     -- null: the server's default
    change_counter bigint not null default 0,           -- see "The counter" in the document
    created_at     timestamptz not null default now(),
    last_sign_in_at timestamptz,
    unique (issuer, subject)
);

create table computers (
    user_id     uuid not null references users on delete cascade,
    computer_id text not null,                          -- random, made by the client
    name        text not null,
    primary key (user_id, computer_id)
);

-- Sign-ins under way. Deleted when collected or too old.
create table sign_ins (
    poll_secret_hash bytea primary key check (length(poll_secret_hash) = 32),
    user_code      text not null unique,
    client_name    text not null,
    client_version text not null,
    computer_id    text not null,
    computer_name  text not null,
    profile_key    text not null,
    profile_label  text not null,
    rights         smallint[] not null,                 -- the numbers of cairn.v1.Right
    state          smallint not null,                   -- cairn.v1.SignInState
    user_id        uuid references users on delete cascade, -- who approved it
    created_at     timestamptz not null default now(),
    expires_at     timestamptz not null
);

-- A revoked token is a deleted row.
create table tokens (
    token_id       uuid primary key,
    user_id        uuid not null references users on delete cascade,
    token_hash     bytea not null unique check (length(token_hash) = 32),
    personal_name  text,                                -- only on personal tokens
    client_name    text,
    client_version text,
    computer_id    text,
    profile_key    text,
    profile_label  text,
    rights         smallint[] not null,
    admin_until    timestamptz,
    created_at     timestamptz not null default now(),
    last_used_at   timestamptz not null default now(),  -- written at most once an hour
    expires_at     timestamptz not null,
    foreign key (user_id, computer_id) references computers (user_id, computer_id),
    check ((personal_name is null) = (computer_id is not null and client_name is not null and profile_key is not null)),
    -- Connecting the same profile again replaces its token.
    unique (user_id, computer_id, client_name, profile_key)
);

-- ---- Files ----

-- What is on disk.
create table files (
    sha256     bytea primary key check (length(sha256) = 32),
    size_bytes bigint not null check (size_bytes >= 0),
    created_at timestamptz not null default now()
);

-- Who sent what. Without a row here, a user is told nothing about a file.
create table user_files (
    user_id     uuid not null references users on delete cascade,
    sha256      bytea not null references files,
    sent_at     timestamptz not null default now(),     -- renewed when sent again: the day for registering starts anew
    computer_id text,
    primary key (user_id, sha256)
);
create index user_files_by_file on user_files (sha256);

-- ---- Runs ----

-- One user's entry for one run: cairn.v1.Run. Everything but trashed_at and change_number is worked out from its files.
create table runs (
    run_id          uuid primary key,
    user_id         uuid not null references users on delete cascade,
    change_number   bigint not null,
    trashed_at      timestamptz,

    -- Null while none of the run's files can be read.
    seed            text,
    start_time      timestamptz,
    characters      text[],
    player_count    integer,
    ascension       integer,
    game_mode       text,
    custom          boolean,
    acts            text[],
    modifiers       text[],
    result          smallint,                           -- cairn.v1.RunResult
    floor           integer,
    score           bigint,
    run_time_seconds integer,
    game_version    text,

    list_time       timestamptz not null,               -- what lists sort by: start_time, a branch's branch_time, else the upload
    match_key       bytea check (length(match_key) = 32), -- see "Matching" in the document. Null for branches and runs not read yet

    branch_time        timestamptz,                     -- set: made by Take over
    branch_source_file text,
    branch_source_hash bytea,
    branch_source_run  uuid,
    branch_root_run    uuid,                            -- the first run of a chain of branches

    unique (user_id, change_number),
    unique (user_id, run_id),
    foreign key (user_id, branch_source_run) references runs (user_id, run_id) on delete set null (branch_source_run),
    foreign key (user_id, branch_root_run)   references runs (user_id, run_id) on delete set null (branch_root_run)
);
create index runs_by_time  on runs (user_id, list_time desc, run_id desc);
create index runs_by_match on runs (match_key, start_time) where match_key is not null;
create index runs_by_root  on runs (branch_root_run) where branch_root_run is not null;
create index runs_by_source on runs (branch_source_run) where branch_source_run is not null;
create index runs_by_branch_source_hash on runs (user_id, branch_source_hash) where branch_source_hash is not null;

create table tapes (
    tape_id             uuid primary key,
    user_id             uuid not null,
    run_id              uuid not null,
    sha256              bytea not null,
    file_name           text not null,
    content_hash        bytea check (length(content_hash) = 32), -- null while not read
    state               smallint not null,              -- cairn.v1.TapeState
    recompressed        boolean not null default false,
    seat                integer,                        -- co-op only
    not_mine            boolean not null default false,
    without_account_ids boolean not null default false,
    recorder_version    text not null default '',
    computer_id         text,
    uploaded_at         timestamptz not null default now(),
    read_by             integer not null,               -- the reader's version: an older one means "read it again"
    foreign key (user_id, run_id) references runs (user_id, run_id) on delete cascade,
    foreign key (user_id, sha256) references user_files (user_id, sha256),
    unique (user_id, tape_id),
    unique (user_id, sha256),
    unique (user_id, content_hash)                      -- one recording once, however it is compressed
);
create index tapes_by_run     on tapes (user_id, run_id);
create index tapes_to_reread  on tapes (read_by);
create index tapes_not_read_yet on tapes (uploaded_at desc) where state = 2;

create table run_files (
    run_file_id uuid primary key,
    user_id     uuid not null,
    run_id      uuid not null,
    sha256      bytea not null,
    file_name   text not null,
    origin      smallint not null,                      -- cairn.v1.RunFileOrigin
    not_mine    boolean not null default false,
    uploaded_at timestamptz not null default now(),
    read_by     integer not null,
    foreign key (user_id, run_id) references runs (user_id, run_id) on delete cascade,
    foreign key (user_id, sha256) references user_files (user_id, sha256),
    unique (user_id, run_id),                           -- at most one
    unique (user_id, sha256)
);

-- ---- Deletions ----

-- For ListChanges: runs that are gone.
create table purged_runs (
    user_id       uuid not null references users on delete cascade,
    change_number bigint not null,
    run_id        uuid not null,
    merged_into   uuid,                                 -- set: not deleted, but joined with another run
    purged_at     timestamptz not null default now(),
    primary key (user_id, change_number)
);

-- For uploads: what not to take again.
create table purge_marks (
    user_id   uuid not null references users on delete cascade,
    kind      smallint not null check (kind in (1, 2, 3)), -- 1 a tape's content hash, 2 a tape's file hash, 3 a .run's seed and exact start time, hashed
    mark      bytea not null check (length(mark) = 32),
    purged_at timestamptz not null default now(),
    primary key (user_id, kind, mark)
);

-- ---- For admins ----

-- Refused uploads. Kept for 30 days. Tapes that are not read yet come from the tapes table.
create table upload_problems (
    problem_id bigint generated always as identity primary key,
    user_id    uuid not null references users on delete cascade,
    at         timestamptz not null default now(),
    sha256     bytea,
    size_bytes bigint,
    reason     text not null,
    message    text not null
);
create index upload_problems_by_time on upload_problems (at desc);

-- ---- Version 1.1 ----

create table links (
    link_id    uuid primary key,
    user_id    uuid not null references users on delete cascade,
    tape_id    uuid not null,
    token      text not null unique,                    -- not hashed: lists show the address again
    created_at timestamptz not null default now(),
    expires_at timestamptz,
    foreign key (user_id, tape_id) references tapes (user_id, tape_id) on delete cascade
);
create index links_by_tape on links (tape_id);
