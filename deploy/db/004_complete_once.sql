BEGIN;
CREATE TABLE codeflow.job_receipts (
    org_id uuid NOT NULL, project_id uuid NOT NULL, run_id uuid NOT NULL, node_id text NOT NULL,
    worker_id uuid NOT NULL, fence bigint NOT NULL, passed boolean NOT NULL, event_cursor bigint NOT NULL,
    PRIMARY KEY(org_id,project_id,run_id,node_id),
    FOREIGN KEY(org_id,project_id,run_id,node_id) REFERENCES codeflow.jobs,
    FOREIGN KEY(org_id,project_id,run_id,event_cursor) REFERENCES codeflow.run_events
);
ALTER TABLE codeflow.job_receipts ENABLE ROW LEVEL SECURITY;
ALTER TABLE codeflow.job_receipts FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant ON codeflow.job_receipts USING(org_id=nullif(current_setting('codeflow.org',true),'')::uuid)
    WITH CHECK(org_id=nullif(current_setting('codeflow.org',true),'')::uuid);
CREATE FUNCTION codeflow.complete_job(target_project uuid,target_run uuid,target_node text,worker uuid,expected_fence bigint,passed_check boolean)
RETURNS bigint LANGUAGE plpgsql VOLATILE STRICT SECURITY INVOKER SET search_path=pg_catalog AS $body$
DECLARE selected codeflow.jobs%ROWTYPE; prior codeflow.job_receipts%ROWTYPE; position bigint;
BEGIN
    SELECT * INTO selected FROM codeflow.jobs WHERE project_id=target_project AND run_id=target_run AND node_id=target_node FOR UPDATE;
    IF NOT FOUND THEN RETURN NULL; END IF;
    SELECT * INTO prior FROM codeflow.job_receipts WHERE org_id=selected.org_id AND project_id=target_project AND run_id=target_run AND node_id=target_node;
    IF FOUND THEN
        IF prior.worker_id=worker AND prior.fence=expected_fence AND prior.passed=passed_check THEN RETURN prior.event_cursor; END IF;
        RETURN NULL;
    END IF;
    IF NOT codeflow.finish_job(target_project,target_run,target_node,worker,expected_fence,passed_check) THEN RETURN NULL; END IF;
    position:=codeflow.append_event(target_project,target_run,gen_random_uuid(),CASE WHEN passed_check THEN 'job.succeeded' ELSE 'job.failed' END);
    INSERT INTO codeflow.job_receipts VALUES(selected.org_id,target_project,target_run,target_node,worker,expected_fence,passed_check,position);
    RETURN position;
END $body$;
REVOKE ALL ON FUNCTION codeflow.complete_job(uuid,uuid,text,uuid,bigint,boolean) FROM PUBLIC;
COMMIT;
