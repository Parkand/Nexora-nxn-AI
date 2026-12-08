CREATE ROLE cf_test_worker;
GRANT USAGE ON SCHEMA codeflow TO cf_test_worker;
GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA codeflow TO cf_test_worker;
GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA codeflow TO cf_test_worker;
SET ROLE cf_test_worker;
BEGIN;
SET LOCAL codeflow.org='00000000-0000-0000-0000-000000000001';
INSERT INTO codeflow.organizations VALUES ('00000000-0000-0000-0000-000000000001');
INSERT INTO codeflow.projects SELECT org_id,org_id FROM codeflow.organizations;
INSERT INTO codeflow.runs SELECT org_id,project_id,org_id,'workspace' FROM codeflow.projects;
INSERT INTO codeflow.jobs(org_id,project_id,run_id,node_id) SELECT org_id,project_id,run_id,'build' FROM codeflow.runs;
COMMIT;
DO $test$
BEGIN
    IF EXISTS (SELECT FROM codeflow.jobs) THEN RAISE EXCEPTION 'context leaked across transactions'; END IF;
END $test$;
BEGIN;
SET LOCAL codeflow.org='00000000-0000-0000-0000-000000000002';
DO $test$
BEGIN
    IF EXISTS (SELECT FROM codeflow.runs) THEN RAISE EXCEPTION 'cross-tenant read'; END IF;
    BEGIN
        INSERT INTO codeflow.organizations VALUES ('00000000-0000-0000-0000-000000000003');
        RAISE EXCEPTION 'cross-tenant insert';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
END $test$;
COMMIT;
BEGIN;
SET LOCAL codeflow.org='00000000-0000-0000-0000-000000000001';
DO $test$
DECLARE scope uuid := current_setting('codeflow.org')::uuid; worker uuid := gen_random_uuid(); old_lease record; fresh_lease record;
BEGIN
    SELECT * INTO STRICT old_lease FROM codeflow.claim_job(scope,worker);
    IF codeflow.renew_job(scope,scope,'build',gen_random_uuid(),old_lease.fence) IS NOT NULL THEN RAISE EXCEPTION 'foreign renew'; END IF;
    IF codeflow.renew_job(scope,scope,'build',worker,old_lease.fence) IS NULL THEN RAISE EXCEPTION 'valid renew'; END IF;
    IF EXISTS(SELECT FROM codeflow.claim_job(scope,worker)) THEN RAISE EXCEPTION 'duplicate lease'; END IF;
    UPDATE codeflow.jobs SET deadline=clock_timestamp()-interval '1 second';
    IF codeflow.finish_job(scope,scope,'build',worker,old_lease.fence,true) THEN RAISE EXCEPTION 'expired completion'; END IF;
    SELECT * INTO STRICT fresh_lease FROM codeflow.claim_job(scope,worker);
    IF codeflow.finish_job(scope,scope,'build',worker,old_lease.fence,true) THEN RAISE EXCEPTION 'stale completion'; END IF;
    IF NOT codeflow.finish_job(scope,scope,'build',worker,fresh_lease.fence,true) THEN RAISE EXCEPTION 'valid lease rejected'; END IF;
    IF EXISTS(SELECT FROM codeflow.claim_job(scope,worker)) THEN RAISE EXCEPTION 'replayed completion'; END IF;
    IF codeflow.append_event(scope,scope,worker,'job.succeeded')<>1 THEN RAISE EXCEPTION 'cursor'; END IF;
    IF codeflow.append_event(scope,scope,worker,'job.succeeded')<>1 THEN RAISE EXCEPTION 'replay cursor'; END IF;
    BEGIN
        PERFORM codeflow.append_event(scope,scope,worker,'job.failed');
        RAISE EXCEPTION 'operation conflict was accepted';
    EXCEPTION WHEN invalid_parameter_value THEN NULL;
    END;
    IF (SELECT count(*) FROM codeflow.run_events)<>1 THEN RAISE EXCEPTION 'duplicate event'; END IF;
END $test$;
COMMIT;
