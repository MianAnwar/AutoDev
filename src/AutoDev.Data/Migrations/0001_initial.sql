-- AutoDev PostgreSQL schema, version 1 (spec Sections 3.1, 8.7, 8.8, 9.4, 10.4 and 10.10).
-- Metadata only: no message bodies, prompts, completions, code or PHI are ever stored here.

-- Durable inbox (ingress writes, the dispatcher's InboxRelay reads). Raw bodies live only in the restricted container.
CREATE TABLE inbox_events (
    key             text PRIMARY KEY,                -- slack:{team_id}:{event_id}, teams:{tenantId}:{activity.id}, gh:{delivery}
    source          text        NOT NULL,
    blob_ref        text        NOT NULL,
    body_sha256     char(64)    NOT NULL,
    received_at     timestamptz NOT NULL,
    routing         jsonb       NOT NULL DEFAULT '{}'::jsonb,
    synthetic       boolean     NOT NULL DEFAULT false,
    status          text        NOT NULL DEFAULT 'pending' CHECK (status IN ('pending', 'dispatched', 'parked')),
    attempts        integer     NOT NULL DEFAULT 0,
    last_error_code text,
    case_id         text,
    leased_until    timestamptz,
    dispatched_at   timestamptz,
    expires_at      timestamptz NOT NULL                -- 25 h for chat keys, 45 days for GitHub deliveries
);
CREATE INDEX inbox_events_pending ON inbox_events (received_at) WHERE status = 'pending';
CREATE INDEX inbox_events_expires ON inbox_events (expires_at);

-- Outbox for analytics (case transitions and other facts published downstream).
CREATE TABLE outbox_events (
    id           bigserial PRIMARY KEY,
    topic        text        NOT NULL,
    key          text        NOT NULL,
    payload      jsonb       NOT NULL,
    created_at   timestamptz NOT NULL,
    published_at timestamptz
);
CREATE INDEX outbox_events_unpublished ON outbox_events (id) WHERE published_at IS NULL;

-- Thread-to-case map: one current case per thread; a reopen supersedes the old mapping and records reopen_of.
CREATE TABLE case_id_sequences (
    year       integer PRIMARY KEY,
    last_value bigint  NOT NULL
);
CREATE TABLE case_threads (
    case_id       text PRIMARY KEY,
    thread_key    text        NOT NULL,
    tenant        text        NOT NULL,
    created_at    timestamptz NOT NULL,
    reopen_of     text REFERENCES case_threads (case_id),
    superseded_at timestamptz
);
CREATE UNIQUE INDEX case_threads_thread_key ON case_threads (thread_key) WHERE superseded_at IS NULL;

-- Case read model for the portal (metadata from CaseStatus).
CREATE TABLE case_read_model (
    case_id          text PRIMARY KEY,
    tenant           text        NOT NULL,
    state            text        NOT NULL,
    state_entered_at timestamptz NOT NULL,
    status           jsonb       NOT NULL,
    updated_at       timestamptz NOT NULL
);
CREATE INDEX case_read_model_state ON case_read_model (tenant, state);

-- Idempotency keys per side effect (Section 10.4): LLM step outputs, chat message refs and similar.
CREATE TABLE idempotency_keys (
    key        text PRIMARY KEY,
    scope      text        NOT NULL,
    value      jsonb       NOT NULL,
    created_at timestamptz NOT NULL,
    expires_at timestamptz NOT NULL
);
CREATE INDEX idempotency_keys_expires ON idempotency_keys (expires_at);

-- Hash-chained audit ledger (Section 8.8): hash = SHA-256(prev_hash || canonical_json(event)); one chain per tenant.
-- The ledger role is INSERT-only (grants are a deployment concern); the DBA and ledger roles are separate.
CREATE TABLE ledger_events (
    tenant             text        NOT NULL,
    seq                bigint      NOT NULL,
    case_id            text,
    ts                 timestamptz NOT NULL,
    actor_type         text        NOT NULL,
    actor_id           text        NOT NULL,
    action             text        NOT NULL,
    object_ref         text,
    payload_sha256     text,
    policy_version     text,
    policy_decision_id text,
    trace_id           text,
    event_key          text        NOT NULL,
    event_class        text        NOT NULL,
    prev_hash          char(64)    NOT NULL,
    hash               char(64)    NOT NULL,
    PRIMARY KEY (tenant, seq),
    UNIQUE (tenant, event_key)
);
CREATE INDEX ledger_events_case ON ledger_events (case_id);

-- Hourly anchors of the chain head, also written to the WORM ledger-anchors container.
CREATE TABLE ledger_anchors (
    tenant      text        NOT NULL,
    seq         bigint      NOT NULL,
    hash        char(64)    NOT NULL,
    count       bigint      NOT NULL,
    anchored_at timestamptz NOT NULL,
    blob_name   text        NOT NULL,
    PRIMARY KEY (tenant, seq)
);

-- Transactional budget ledger (Section 10.10). Redis holds only the gateway's rate buckets.
CREATE TABLE tenant_budgets (
    tenant           text PRIMARY KEY,
    daily_budget_usd numeric(12, 2) NOT NULL
);
CREATE TABLE tenant_daily_spend (
    tenant        text           NOT NULL,
    day           date           NOT NULL,
    committed_usd numeric(14, 6) NOT NULL DEFAULT 0,
    reserved_usd  numeric(14, 6) NOT NULL DEFAULT 0,
    PRIMARY KEY (tenant, day)
);
CREATE TABLE case_budgets (
    tenant       text           NOT NULL,
    case_id      text           NOT NULL,
    tier         text,
    cap_usd      numeric(12, 4) NOT NULL,
    tier_cap_usd numeric(12, 4) NOT NULL,
    spent_usd    numeric(14, 6) NOT NULL DEFAULT 0,
    reserved_usd numeric(14, 6) NOT NULL DEFAULT 0,
    updated_at   timestamptz    NOT NULL,
    PRIMARY KEY (tenant, case_id)
);
CREATE TABLE budget_adjustments (
    tenant          text           NOT NULL,
    case_id         text           NOT NULL,
    event_key       text           NOT NULL,
    new_cap_usd     numeric(12, 4) NOT NULL,
    reason          text           NOT NULL,
    gate_id         text,
    approved_by_oid text,
    created_at      timestamptz    NOT NULL,
    PRIMARY KEY (tenant, case_id, event_key)
);
CREATE TABLE budget_holds (
    hold_id         text PRIMARY KEY,
    idempotency_key text UNIQUE    NOT NULL,
    tenant          text           NOT NULL,
    case_id         text           NOT NULL,
    step            text           NOT NULL,
    lane            text           NOT NULL,
    day             date           NOT NULL,
    reserved_usd    numeric(14, 6) NOT NULL,
    committed_usd   numeric(14, 6),
    status          text           NOT NULL CHECK (status IN ('held', 'committed', 'released')),
    team            text,
    lob             text,
    repo            text,
    created_at      timestamptz    NOT NULL,
    settled_at      timestamptz
);
CREATE INDEX budget_holds_open ON budget_holds (created_at) WHERE status = 'held';
CREATE TABLE cost_entries (
    id                    bigserial PRIMARY KEY,
    tenant                text           NOT NULL,
    case_id               text           NOT NULL,
    day                   date           NOT NULL,
    step                  text           NOT NULL,
    model                 text,
    request_id            text,
    input_tokens          bigint         NOT NULL,
    cache_write_5m_tokens bigint         NOT NULL,
    cache_write_1h_tokens bigint         NOT NULL,
    cache_read_tokens     bigint         NOT NULL,
    output_tokens         bigint         NOT NULL,
    usd                   numeric(14, 6) NOT NULL,
    team                  text,
    lob                   text,
    repo                  text,
    source                text           NOT NULL CHECK (source IN ('usage', 'reservation', 'reconciliation')),
    hold_id               text,
    created_at            timestamptz    NOT NULL
);
CREATE INDEX cost_entries_tenant_day ON cost_entries (tenant, day);

-- Kill-switch state and history (Section 8.7). App Configuration flags are the fast path; this is the durable record.
CREATE TABLE kill_switches (
    id               text PRIMARY KEY,
    level            text        NOT NULL,
    scope_kind       text        NOT NULL,
    scope_value      text,
    reason_code      text        NOT NULL,
    command_id       text,
    engaged_at       timestamptz NOT NULL,
    engaged_by_hash  text,
    released_at      timestamptz,
    released_by_hash text
);
CREATE INDEX kill_switches_active ON kill_switches (level) WHERE released_at IS NULL;

-- Artifact index and manifest mirror (Sections 6.1 to 6.4): content-addressed, write-once.
CREATE TABLE artifact_index (
    artifact_id     text PRIMARY KEY,
    tenant          text        NOT NULL,
    case_id         text        NOT NULL,
    phase           text        NOT NULL,
    attempt_label   text        NOT NULL,
    type            text        NOT NULL,
    sha256          char(64)    NOT NULL,
    container       text        NOT NULL,
    blob_name       text        NOT NULL,
    manifest        jsonb       NOT NULL,
    superseded_by   text,
    retention_until date        NOT NULL,
    legal_hold      boolean     NOT NULL DEFAULT false,
    worm            boolean     NOT NULL DEFAULT false,
    created_at      timestamptz NOT NULL,
    UNIQUE (tenant, case_id, phase, attempt_label, type, sha256)
);
CREATE INDEX artifact_index_case ON artifact_index (case_id);
CREATE INDEX artifact_index_retention ON artifact_index (retention_until) WHERE NOT legal_hold;

-- Agent checkpoint pointers: written If-Match on (agent_run_id, attempt, turn) so a stale attempt never wins.
CREATE TABLE agent_checkpoints (
    agent_run_id text PRIMARY KEY,
    attempt      integer     NOT NULL,
    turn         integer     NOT NULL,
    checkpoint   jsonb       NOT NULL,
    updated_at   timestamptz NOT NULL
);
