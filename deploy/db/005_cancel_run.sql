BEGIN;
ALTER TABLE codeflow.jobs DROP CONSTRAINT jobs_state_check;
ALTER TABLE codeflow.jobs ADD CHECK(state IN ('queued','leased','succeeded','failed','cancelled'));
ALTER TABLE codeflow.run_events DROP CONSTRAINT run_events_kind_check;
ALTER TABLE codeflow.run_events ADD CHECK(kind IN ('run.created','job.succeeded','job.failed','run.cancelled'));
ALTER TABLE codeflow.runs ADD COLUMN cancel_actor uuid, ADD COLUMN cancel_reason text,
    ADD COLUMN cancel_operation uuid, ADD COLUMN cancel_cursor bigint,
    ADD CHECK(num_nonnulls(cancel_actor,cancel_reason,cancel_operation,cancel_cursor) IN (0,4));

CREATE FUNCTION codeflow.guard_new_job() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path=pg_catalog AS $body$
DECLARE stopped bigint;
BEGIN
    SELECT cancel_cursor INTO STRICT stopped FROM codeflow.runs WHERE org_id=NEW.org_id
        AND project_id=NEW.project_id AND run_id=NEW.run_id FOR SHARE;
    IF stopped IS NOT NULL THEN RAISE EXCEPTION 'run cancelled' USING ERRCODE='55000'; END IF;
    RETURN NEW;
END $body$;
CREATE TRIGGER check_run_before_enqueue BEFORE INSERT ON codeflow.jobs FOR EACH ROW EXECUTE FUNCTION codeflow.guard_new_job();

ALTER FUNCTION codeflow.complete_job(uuid,uuid,text,uuid,bigint,boolean) RENAME TO record_job_completion;
CREATE FUNCTION codeflow.complete_job(target_project uuid,target_run uuid,target_node text,worker uuid,expected_fence bigint,passed_check boolean)
RETURNS bigint LANGUAGE plpgsql VOLATILE STRICT SECURITY INVOKER SET search_path=pg_catalog AS $body$
BEGIN
    PERFORM 1 FROM codeflow.runs WHERE project_id=target_project AND run_id=target_run FOR UPDATE;
    IF NOT FOUND THEN RETURN NULL; END IF;
    RETURN codeflow.record_job_completion(target_project,target_run,target_node,worker,expected_fence,passed_check);
END $body$;

CREATE FUNCTION codeflow.cancel_run(target_project uuid,target_run uuid,actor uuid,operation uuid,reason text)
RETURNS bigint LANGUAGE plpgsql VOLATILE STRICT SECURITY INVOKER SET search_path=pg_catalog AS $body$
DECLARE selected codeflow.runs%ROWTYPE; position bigint;
BEGIN
    IF length(btrim(reason)) NOT BETWEEN 1 AND 512 THEN RAISE EXCEPTION 'invalid reason' USING ERRCODE='22023'; END IF;
    SELECT * INTO selected FROM codeflow.runs WHERE project_id=target_project AND run_id=target_run FOR UPDATE;
    IF NOT FOUND THEN RETURN NULL; END IF;
    IF selected.cancel_cursor IS NOT NULL THEN
        IF selected.cancel_actor=actor AND selected.cancel_operation=operation AND selected.cancel_reason=reason THEN RETURN selected.cancel_cursor; END IF;
        RAISE EXCEPTION 'cancellation conflict' USING ERRCODE='22023';
    END IF;
    UPDATE codeflow.jobs SET state='cancelled',worker_id=NULL,deadline=NULL,fence=fence+1
        WHERE org_id=selected.org_id AND project_id=target_project AND run_id=target_run AND state IN ('queued','leased');
    IF NOT FOUND THEN RETURN NULL; END IF;
    position:=codeflow.append_event(target_project,target_run,operation,'run.cancelled');
    UPDATE codeflow.runs SET cancel_actor=actor,cancel_operation=operation,cancel_reason=reason,cancel_cursor=position
        WHERE org_id=selected.org_id AND project_id=target_project AND run_id=target_run;
    RETURN position;
END $body$;
REVOKE ALL ON FUNCTION codeflow.complete_job(uuid,uuid,text,uuid,bigint,boolean),codeflow.cancel_run(uuid,uuid,uuid,uuid,text) FROM PUBLIC;
COMMIT;
