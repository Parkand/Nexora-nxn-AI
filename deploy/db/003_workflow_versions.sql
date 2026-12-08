BEGIN;
CREATE TABLE codeflow.workflow_versions (
    org_id uuid NOT NULL, project_id uuid NOT NULL, workflow_id uuid NOT NULL,
    version_no bigint NOT NULL CHECK(version_no>0),
    source_kind text NOT NULL CHECK(source_kind IN ('workspace','github')),
    definition jsonb NOT NULL CHECK(jsonb_typeof(definition)='object'),
    entry_id text NOT NULL CHECK(length(entry_id) BETWEEN 1 AND 128),
    PRIMARY KEY(org_id,project_id,workflow_id,version_no),
    UNIQUE(org_id,project_id,workflow_id,version_no,source_kind),
    FOREIGN KEY(org_id,project_id) REFERENCES codeflow.projects
);
CREATE FUNCTION codeflow.reject_version_mutation() RETURNS trigger
LANGUAGE plpgsql SET search_path=pg_catalog AS $body$
BEGIN
    RAISE EXCEPTION 'workflow version is immutable' USING ERRCODE='55000';
END $body$;
CREATE TRIGGER immutable_version BEFORE UPDATE OR DELETE ON codeflow.workflow_versions
    FOR EACH ROW EXECUTE FUNCTION codeflow.reject_version_mutation();
ALTER TABLE codeflow.runs ADD COLUMN workflow_id uuid, ADD COLUMN version_no bigint,
    ADD CHECK ((workflow_id IS NULL)=(version_no IS NULL)),
    ADD FOREIGN KEY(org_id,project_id,workflow_id,version_no,source_kind)
    REFERENCES codeflow.workflow_versions(org_id,project_id,workflow_id,version_no,source_kind);
CREATE TABLE codeflow.run_starts (
    org_id uuid NOT NULL, project_id uuid NOT NULL, actor_id uuid NOT NULL, request_key uuid NOT NULL,
    run_id uuid NOT NULL, input_digest text NOT NULL CHECK(input_digest ~ '^[0-9a-f]{64}$'),
    PRIMARY KEY(org_id,project_id,actor_id,request_key),
    FOREIGN KEY(org_id,project_id,run_id) REFERENCES codeflow.runs DEFERRABLE INITIALLY DEFERRED
);
ALTER TABLE codeflow.workflow_versions ENABLE ROW LEVEL SECURITY;
ALTER TABLE codeflow.workflow_versions FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant ON codeflow.workflow_versions USING(org_id=nullif(current_setting('codeflow.org',true),'')::uuid)
    WITH CHECK(org_id=nullif(current_setting('codeflow.org',true),'')::uuid);
ALTER TABLE codeflow.run_starts ENABLE ROW LEVEL SECURITY;
ALTER TABLE codeflow.run_starts FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant ON codeflow.run_starts USING(org_id=nullif(current_setting('codeflow.org',true),'')::uuid)
    WITH CHECK(org_id=nullif(current_setting('codeflow.org',true),'')::uuid);
CREATE FUNCTION codeflow.start_version(target_project uuid,workflow uuid,version bigint,source text,actor uuid,request uuid,input_hash text)
RETURNS uuid LANGUAGE plpgsql VOLATILE STRICT SECURITY INVOKER SET search_path=pg_catalog AS $body$
DECLARE pinned codeflow.workflow_versions%ROWTYPE; prior codeflow.run_starts%ROWTYPE; selected_run uuid:=gen_random_uuid();
BEGIN
    SELECT * INTO STRICT pinned FROM codeflow.workflow_versions
        WHERE project_id=target_project AND workflow_id=workflow AND version_no=version AND source_kind=source;
    INSERT INTO codeflow.run_starts(org_id,project_id,actor_id,request_key,run_id,input_digest)
        VALUES(pinned.org_id,target_project,actor,request,selected_run,input_hash) ON CONFLICT DO NOTHING;
    IF NOT FOUND THEN
        SELECT * INTO STRICT prior FROM codeflow.run_starts WHERE org_id=pinned.org_id AND project_id=target_project
            AND actor_id=actor AND request_key=request;
        IF prior.input_digest<>input_hash OR NOT EXISTS(SELECT FROM codeflow.runs WHERE org_id=pinned.org_id
            AND project_id=target_project AND run_id=prior.run_id AND workflow_id=workflow AND version_no=version AND source_kind=source)
        THEN RAISE EXCEPTION 'request conflict' USING ERRCODE='22023'; END IF;
        RETURN prior.run_id;
    END IF;
    INSERT INTO codeflow.runs(org_id,project_id,run_id,source_kind,workflow_id,version_no)
        VALUES(pinned.org_id,target_project,selected_run,source,workflow,version);
    INSERT INTO codeflow.jobs(org_id,project_id,run_id,node_id) VALUES(pinned.org_id,target_project,selected_run,pinned.entry_id);
    PERFORM codeflow.append_event(target_project,selected_run,gen_random_uuid(),'run.created');
    RETURN selected_run;
END $body$;
REVOKE ALL ON FUNCTION codeflow.start_version(uuid,uuid,bigint,text,uuid,uuid,text) FROM PUBLIC;
COMMIT;
