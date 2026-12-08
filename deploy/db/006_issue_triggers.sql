BEGIN;
CREATE TABLE codeflow.issue_bindings (
    org_id uuid NOT NULL, project_id uuid NOT NULL, binding_id uuid NOT NULL,
    repository bigint NOT NULL CHECK(repository>0), installation bigint NOT NULL CHECK(installation>0),
    workflow_id uuid NOT NULL, version_no bigint NOT NULL, enabled boolean NOT NULL DEFAULT false,
    source_kind text NOT NULL DEFAULT 'github' CHECK(source_kind='github'),
    PRIMARY KEY(org_id,project_id,binding_id),
    FOREIGN KEY(org_id,project_id,workflow_id,version_no,source_kind)
        REFERENCES codeflow.workflow_versions(org_id,project_id,workflow_id,version_no,source_kind)
);
CREATE TABLE codeflow.issue_deliveries (
    org_id uuid NOT NULL, project_id uuid NOT NULL, binding_id uuid NOT NULL,
    delivery uuid NOT NULL, repository bigint NOT NULL, installation bigint NOT NULL,
    issue bigint NOT NULL CHECK(issue>0), body_digest text NOT NULL CHECK(body_digest ~ '^[0-9a-f]{64}$'),
    run_id uuid NOT NULL,
    PRIMARY KEY(org_id,project_id,binding_id,delivery),
    UNIQUE(org_id,project_id,binding_id,repository,installation,issue),
    FOREIGN KEY(org_id,project_id,binding_id) REFERENCES codeflow.issue_bindings,
    FOREIGN KEY(org_id,project_id,run_id) REFERENCES codeflow.runs
);
ALTER TABLE codeflow.issue_bindings ENABLE ROW LEVEL SECURITY;
ALTER TABLE codeflow.issue_bindings FORCE ROW LEVEL SECURITY;
ALTER TABLE codeflow.issue_deliveries ENABLE ROW LEVEL SECURITY;
ALTER TABLE codeflow.issue_deliveries FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant ON codeflow.issue_bindings USING(org_id=nullif(current_setting('codeflow.org',true),'')::uuid)
    WITH CHECK(org_id=nullif(current_setting('codeflow.org',true),'')::uuid);
CREATE POLICY tenant ON codeflow.issue_deliveries USING(org_id=nullif(current_setting('codeflow.org',true),'')::uuid)
    WITH CHECK(org_id=nullif(current_setting('codeflow.org',true),'')::uuid);
COMMIT;
