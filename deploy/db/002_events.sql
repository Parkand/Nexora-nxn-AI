BEGIN;
CREATE FUNCTION codeflow.renew_job(target_project uuid,target_run uuid,target_node text,worker uuid,expected_fence bigint)
RETURNS timestamptz LANGUAGE sql VOLATILE STRICT SECURITY INVOKER SET search_path = pg_catalog AS $body$
    UPDATE codeflow.jobs SET deadline=clock_timestamp()+interval '60 seconds'
    WHERE project_id=target_project AND run_id=target_run AND node_id=target_node
        AND state='leased' AND worker_id=worker AND fence=expected_fence AND deadline>clock_timestamp()
    RETURNING deadline
$body$;
REVOKE ALL ON FUNCTION codeflow.renew_job(uuid,uuid,text,uuid,bigint) FROM PUBLIC;
ALTER TABLE codeflow.runs ADD COLUMN event_cursor bigint NOT NULL DEFAULT 0 CHECK(event_cursor>=0);
CREATE TABLE codeflow.run_events (
    org_id uuid NOT NULL, project_id uuid NOT NULL, run_id uuid NOT NULL, cursor bigint NOT NULL,
    operation_id uuid NOT NULL, kind text NOT NULL CHECK(kind IN ('run.created','job.succeeded','job.failed')),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY(org_id,project_id,run_id,cursor),
    UNIQUE(org_id,project_id,run_id,operation_id),
    FOREIGN KEY(org_id,project_id,run_id) REFERENCES codeflow.runs
);
ALTER TABLE codeflow.run_events ENABLE ROW LEVEL SECURITY;
ALTER TABLE codeflow.run_events FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant ON codeflow.run_events USING(org_id=nullif(current_setting('codeflow.org',true),'')::uuid)
    WITH CHECK(org_id=nullif(current_setting('codeflow.org',true),'')::uuid);
CREATE FUNCTION codeflow.append_event(target_project uuid,target_run uuid,operation uuid,event_kind text)
RETURNS bigint LANGUAGE plpgsql VOLATILE STRICT SECURITY INVOKER SET search_path = pg_catalog AS $body$
DECLARE previous codeflow.run_events%ROWTYPE; current_run codeflow.runs%ROWTYPE;
BEGIN
    SELECT * INTO STRICT current_run FROM codeflow.runs
        WHERE project_id=target_project AND run_id=target_run FOR UPDATE;
    SELECT * INTO previous FROM codeflow.run_events WHERE project_id=target_project AND run_id=target_run AND operation_id=operation;
    IF FOUND THEN
        IF previous.kind<>event_kind THEN RAISE EXCEPTION 'operation conflict' USING ERRCODE='22023'; END IF;
        RETURN previous.cursor;
    END IF;
    UPDATE codeflow.runs SET event_cursor=event_cursor+1 WHERE org_id=current_run.org_id AND project_id=target_project AND run_id=target_run;
    INSERT INTO codeflow.run_events(org_id,project_id,run_id,cursor,operation_id,kind)
        VALUES(current_run.org_id,target_project,target_run,current_run.event_cursor+1,operation,event_kind);
    RETURN current_run.event_cursor+1;
END $body$;
REVOKE ALL ON FUNCTION codeflow.append_event(uuid,uuid,uuid,text) FROM PUBLIC;
COMMIT;
