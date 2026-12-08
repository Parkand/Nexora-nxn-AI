BEGIN;
CREATE SCHEMA codeflow;
REVOKE ALL ON SCHEMA codeflow FROM PUBLIC;
CREATE TABLE codeflow.organizations (
    org_id uuid PRIMARY KEY
);
CREATE TABLE codeflow.projects (
    org_id uuid NOT NULL REFERENCES codeflow.organizations,
    project_id uuid NOT NULL,
    PRIMARY KEY (org_id, project_id)
);
CREATE TABLE codeflow.runs (
    org_id uuid NOT NULL,
    project_id uuid NOT NULL,
    run_id uuid NOT NULL,
    source_kind text NOT NULL CHECK (source_kind IN ('github','workspace')),
    PRIMARY KEY (org_id, project_id, run_id),
    FOREIGN KEY (org_id, project_id) REFERENCES codeflow.projects
);
CREATE TABLE codeflow.jobs (
    org_id uuid NOT NULL,
    project_id uuid NOT NULL,
    run_id uuid NOT NULL,
    node_id text NOT NULL CHECK (length(node_id) BETWEEN 1 AND 128),
    state text NOT NULL DEFAULT 'queued' CHECK (state IN ('queued','leased','succeeded','failed')),
    available_at timestamptz NOT NULL DEFAULT now(),
    fence bigint NOT NULL DEFAULT 0,
    worker_id uuid,
    deadline timestamptz,
    PRIMARY KEY (org_id,project_id,run_id,node_id),
    FOREIGN KEY (org_id,project_id,run_id) REFERENCES codeflow.runs,
    CHECK ((state='leased')=(deadline IS NOT NULL)),
    CHECK ((state='leased')=(worker_id IS NOT NULL))
);
CREATE INDEX jobs_claim_idx ON codeflow.jobs(org_id,project_id,available_at,run_id,node_id)
    WHERE state IN ('queued','leased');
DO $migration$
DECLARE relation_name text;
BEGIN
    FOREACH relation_name IN ARRAY ARRAY['organizations','projects','runs','jobs'] LOOP
        EXECUTE format('ALTER TABLE codeflow.%I ENABLE ROW LEVEL SECURITY',relation_name);
        EXECUTE format('ALTER TABLE codeflow.%I FORCE ROW LEVEL SECURITY',relation_name);
        EXECUTE format('CREATE POLICY tenant ON codeflow.%I USING (org_id = nullif(current_setting(''codeflow.org'',true),'''')::uuid) WITH CHECK (org_id = nullif(current_setting(''codeflow.org'',true),'''')::uuid)',relation_name);
    END LOOP;
END $migration$;
CREATE FUNCTION codeflow.claim_job(target_project uuid,worker uuid)
RETURNS TABLE(run_id uuid,node_id text,fence bigint,deadline timestamptz)
LANGUAGE sql VOLATILE STRICT SECURITY INVOKER SET search_path = pg_catalog AS $body$
    WITH next_job AS (
        SELECT jobs.org_id,jobs.project_id,jobs.run_id,jobs.node_id
        FROM codeflow.jobs AS jobs
        WHERE jobs.project_id=target_project AND
            ((jobs.state='queued' AND jobs.available_at<=clock_timestamp()) OR
             (jobs.state='leased' AND jobs.deadline<=clock_timestamp()))
        ORDER BY jobs.available_at,jobs.run_id,jobs.node_id
        LIMIT 1 FOR UPDATE SKIP LOCKED
    )
    UPDATE codeflow.jobs AS jobs SET state='leased',worker_id=worker,
        fence=jobs.fence+1,deadline=clock_timestamp()+interval '60 seconds'
    FROM next_job WHERE (jobs.org_id,jobs.project_id,jobs.run_id,jobs.node_id)=
        (next_job.org_id,next_job.project_id,next_job.run_id,next_job.node_id)
    RETURNING jobs.run_id,jobs.node_id,jobs.fence,jobs.deadline
$body$;
CREATE FUNCTION codeflow.finish_job(target_project uuid,target_run uuid,target_node text,worker uuid,expected_fence bigint,passed boolean)
RETURNS boolean LANGUAGE sql VOLATILE STRICT SECURITY INVOKER SET search_path = pg_catalog AS $body$
    WITH finished AS (
        UPDATE codeflow.jobs SET state=CASE WHEN passed THEN 'succeeded' ELSE 'failed' END,deadline=NULL,worker_id=NULL
        WHERE project_id=target_project AND run_id=target_run AND node_id=target_node
        AND state='leased' AND worker_id=worker AND fence=expected_fence AND deadline>clock_timestamp()
        RETURNING 1
    ) SELECT EXISTS(SELECT FROM finished)
$body$;
REVOKE ALL ON ALL FUNCTIONS IN SCHEMA codeflow FROM PUBLIC;
COMMIT;
