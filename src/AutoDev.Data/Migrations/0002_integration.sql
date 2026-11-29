-- AutoDev PostgreSQL schema, version 2: phase 3 integration (spec Sections 3.1, 3.3, 4.6, 6.4, 8.7 and 10.10).
-- Metadata only, as in version 1: no message bodies, prompts, completions, code or PHI are ever stored here.

-- Gate-click actor tokens get their own short-lived column (Section 4.6: valid 5 minutes) instead of sitting in the
-- routing JSON for the 25-hour dedupe window. The dispatcher clears the token on dispatch; a purge clears it at expiry.
-- not_before is the dispatch back-off shared by every relay replica.
ALTER TABLE inbox_events
    ADD COLUMN actor_token            text,
    ADD COLUMN actor_token_expires_at timestamptz,
    ADD COLUMN not_before             timestamptz,
    ADD CONSTRAINT inbox_events_actor_token_expiry CHECK ((actor_token IS NULL) = (actor_token_expires_at IS NULL));
CREATE INDEX inbox_events_actor_token_expires ON inbox_events (actor_token_expires_at) WHERE actor_token IS NOT NULL;
-- Tokens an earlier ingress wrote into the routing JSON are dropped; they expire within 5 minutes anyway.
UPDATE inbox_events SET routing = routing - 'actorToken' WHERE routing ? 'actorToken';

-- A reopen is keyed by the inbox row that asked for it, so a redelivered "@AutoDev reopen" allocates one case only.
ALTER TABLE case_threads ADD COLUMN reopen_inbox_key text;
CREATE UNIQUE INDEX case_threads_reopen_inbox_key ON case_threads (reopen_inbox_key) WHERE reopen_inbox_key IS NOT NULL;

-- PR-to-case index of the read model. The columns are generated from the stored CaseStatus, so they cannot drift from it;
-- GitHub repo names are case-insensitive, so the repo is lower-cased.
ALTER TABLE case_read_model
    ADD COLUMN pr_repo   text    GENERATED ALWAYS AS (lower((status #>> '{pr,repo,owner}') || '/' || (status #>> '{pr,repo,name}'))) STORED,
    ADD COLUMN pr_number integer GENERATED ALWAYS AS ((status #>> '{pr,number}')::integer) STORED;
CREATE INDEX case_read_model_pr ON case_read_model (tenant, pr_repo, pr_number) WHERE pr_number IS NOT NULL;

-- Pending resume assertions (Section 8.7: K2 and above need distinct APO and SEC assertions), shared by portal replicas.
-- One live assertion per person and pause command; the token is an actor token that expires within 5 minutes.
CREATE TABLE resume_assertions (
    command_id text        NOT NULL,
    actor_oid  text        NOT NULL,
    token      text        NOT NULL,
    expires_at timestamptz NOT NULL,
    created_at timestamptz NOT NULL,
    PRIMARY KEY (command_id, actor_oid)
);
CREATE INDEX resume_assertions_expires ON resume_assertions (expires_at);

-- What AutoDev posted where (Section 6.4), for the nightly OutboundPhiSweepWorkflow: locations and hashes, never the text.
CREATE TABLE outbound_posts (
    id             bigserial PRIMARY KEY,
    tenant         text        NOT NULL,
    case_id        text        NOT NULL,
    event_key      text        NOT NULL,
    target         text        NOT NULL,
    location       text        NOT NULL,
    content_sha256 char(64)    NOT NULL,
    content_ref    jsonb,
    posted_at      timestamptz NOT NULL,
    UNIQUE (tenant, event_key)
);
CREATE INDEX outbound_posts_window ON outbound_posts (tenant, posted_at, id);

-- Tenant-level artifacts (FinOps cost reports, ArtifactScope.ForTenant) need no schema change: artifact_index.case_id
-- holds 'tenant', which is never a valid case ID, and the phase column holds the area ('finops').
