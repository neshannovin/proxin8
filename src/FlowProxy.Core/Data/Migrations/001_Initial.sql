PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS schema_migrations (
    version INTEGER PRIMARY KEY,
    applied_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS sources (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    url_or_path TEXT NOT NULL UNIQUE,
    default_scheme TEXT NOT NULL DEFAULT 'Http',
    interval_minutes INTEGER NOT NULL DEFAULT 30,
    enabled INTEGER NOT NULL DEFAULT 1,
    last_fetch_at TEXT NULL,
    error_count INTEGER NOT NULL DEFAULT 0,
    is_stale INTEGER NOT NULL DEFAULT 0,
    last_ingested_count INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS proxies (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    scheme TEXT NOT NULL,
    host TEXT NOT NULL,
    port INTEGER NOT NULL,
    country TEXT NOT NULL DEFAULT 'US',
    city TEXT NOT NULL DEFAULT '',
    timezone TEXT NOT NULL DEFAULT 'America/New_York',
    asn TEXT NOT NULL DEFAULT '',
    asn_type TEXT NOT NULL DEFAULT 'Unknown',
    latency_ms INTEGER NOT NULL DEFAULT 0,
    anonymity TEXT NOT NULL DEFAULT 'Unknown',
    score INTEGER NOT NULL DEFAULT 0,
    state TEXT NOT NULL DEFAULT 'New',
    success_count INTEGER NOT NULL DEFAULT 0,
    fail_count INTEGER NOT NULL DEFAULT 0,
    ban_count INTEGER NOT NULL DEFAULT 0,
    last_checked_at TEXT NULL,
    cooldown_until TEXT NULL,
    recent_outcomes TEXT NOT NULL DEFAULT '',
    UNIQUE(scheme, host, port)
);

CREATE INDEX IF NOT EXISTS ix_proxies_state_score ON proxies(state, score DESC);

CREATE TABLE IF NOT EXISTS flows (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL UNIQUE,
    version INTEGER NOT NULL DEFAULT 1,
    engine TEXT NOT NULL DEFAULT 'B',
    json_payload TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS stages (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    flow_id INTEGER NOT NULL REFERENCES flows(id) ON DELETE CASCADE,
    stage_order INTEGER NOT NULL,
    url TEXT NOT NULL,
    relative_to_previous INTEGER NOT NULL DEFAULT 0,
    min_wait_ms INTEGER NOT NULL DEFAULT 1000,
    max_wait_ms INTEGER NOT NULL DEFAULT 3000,
    timeout_ms INTEGER NOT NULL DEFAULT 30000,
    on_fail TEXT NOT NULL DEFAULT 'Abort',
    enabled INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS steps (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    stage_id INTEGER NOT NULL REFERENCES stages(id) ON DELETE CASCADE,
    step_order INTEGER NOT NULL,
    step_type TEXT NOT NULL,
    selectors_json TEXT NOT NULL,
    text_value TEXT NULL,
    extra_value TEXT NULL,
    timeout_ms INTEGER NULL,
    optional INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS runs (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    flow_name TEXT NOT NULL,
    engine TEXT NOT NULL,
    requested_count INTEGER NOT NULL,
    started_at TEXT NOT NULL,
    completed_at TEXT NULL,
    status TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS results (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    run_id INTEGER NOT NULL REFERENCES runs(id) ON DELETE CASCADE,
    proxy_id INTEGER NOT NULL,
    proxy_uri TEXT NOT NULL,
    country TEXT NOT NULL,
    asn_type TEXT NOT NULL,
    latency_ms INTEGER NOT NULL,
    engine TEXT NOT NULL,
    stage_reached INTEGER NOT NULL,
    status TEXT NOT NULL,
    error_class TEXT NOT NULL,
    error_message TEXT NULL,
    duration_ms INTEGER NOT NULL,
    screenshots TEXT NOT NULL DEFAULT '',
    timestamp TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS ix_results_run_id ON results(run_id);

CREATE TABLE IF NOT EXISTS events (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    timestamp TEXT NOT NULL,
    level TEXT NOT NULL,
    category TEXT NOT NULL,
    message TEXT NOT NULL
);
