SET ROLE cf_test_worker;
BEGIN;
SET LOCAL codeflow.org='00000000-0000-0000-0000-000000000001';
DO $test$
DECLARE scope uuid:=current_setting('codeflow.org')::uuid; actor uuid:=gen_random_uuid(); request uuid:=gen_random_uuid();
    workflow uuid:=gen_random_uuid(); initial uuid; replay uuid; lease record;
BEGIN
    INSERT INTO codeflow.workflow_versions VALUES(scope,scope,workflow,1,'workspace','{"schemaVersion":1}','entry');
    initial:=codeflow.start_version(scope,workflow,1,'workspace',actor,request,repeat('a',64));
    INSERT INTO codeflow.workflow_versions VALUES(scope,scope,workflow,2,'workspace','{"schemaVersion":1}','start');
    replay:=codeflow.start_version(scope,workflow,1,'workspace',actor,request,repeat('a',64));
    IF replay<>initial OR (SELECT count(*) FROM codeflow.jobs WHERE run_id=initial AND node_id='entry')<>1
        OR (SELECT count(*) FROM codeflow.run_events WHERE run_id=initial AND kind='run.created')<>1
        THEN RAISE EXCEPTION 'replay or pinning failure'; END IF;
    BEGIN
        PERFORM codeflow.start_version(scope,workflow,2,'workspace',actor,request,repeat('a',64));
        RAISE EXCEPTION 'version mismatch';
    EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
    BEGIN
        PERFORM codeflow.start_version(scope,workflow,1,'workspace',actor,request,repeat('b',64));
        RAISE EXCEPTION 'input mismatch';
    EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
    BEGIN
        PERFORM codeflow.start_version(scope,workflow,1,'github',actor,gen_random_uuid(),repeat('a',64));
        RAISE EXCEPTION 'source mismatch';
    EXCEPTION WHEN no_data_found THEN NULL; END;
    BEGIN
        UPDATE codeflow.workflow_versions SET entry_id='bad' WHERE workflow_id=workflow;
        RAISE EXCEPTION 'version mutation';
    EXCEPTION WHEN object_not_in_prerequisite_state THEN NULL; END;
    SELECT * INTO STRICT lease FROM codeflow.claim_job(scope,actor);
    IF lease.run_id<>initial THEN RAISE EXCEPTION 'wrong run claimed'; END IF;
    IF codeflow.complete_job(scope,initial,'entry',actor,lease.fence,true) IS DISTINCT FROM 2 THEN RAISE EXCEPTION 'completion missing'; END IF;
    IF codeflow.complete_job(scope,initial,'entry',actor,lease.fence,true) IS DISTINCT FROM 2 THEN RAISE EXCEPTION 'lost response not recoverable'; END IF;
    IF codeflow.complete_job(scope,initial,'entry',actor,lease.fence,false) IS NOT NULL THEN RAISE EXCEPTION 'contradictory completion'; END IF;
    IF (SELECT count(*) FROM codeflow.run_events WHERE run_id=initial)<>2 THEN RAISE EXCEPTION 'duplicate result event'; END IF;
END $test$;
COMMIT;
