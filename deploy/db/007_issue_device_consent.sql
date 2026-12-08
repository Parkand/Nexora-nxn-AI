BEGIN;
ALTER TABLE codeflow.issue_bindings ADD COLUMN device_id uuid;
CREATE TABLE codeflow.issue_device_grants (
    org_id uuid NOT NULL, project_id uuid NOT NULL, grant_id uuid NOT NULL, device_id uuid NOT NULL,
    binding_id uuid NOT NULL, workflow_id uuid NOT NULL, version_no bigint NOT NULL,
    repository bigint NOT NULL, installation bigint NOT NULL,
    issued_at timestamptz NOT NULL DEFAULT clock_timestamp(), expires_at timestamptz NOT NULL,
    revoked_at timestamptz, CHECK(expires_at>issued_at),
    PRIMARY KEY(org_id,project_id,grant_id),
    FOREIGN KEY(org_id,project_id,binding_id) REFERENCES codeflow.issue_bindings,
    FOREIGN KEY(org_id,project_id,workflow_id,version_no) REFERENCES codeflow.workflow_versions
);
ALTER TABLE codeflow.issue_device_grants ENABLE ROW LEVEL SECURITY;
ALTER TABLE codeflow.issue_device_grants FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant ON codeflow.issue_device_grants USING(org_id=nullif(current_setting('codeflow.org',true),'')::uuid)
    WITH CHECK(org_id=nullif(current_setting('codeflow.org',true),'')::uuid);
ALTER TABLE codeflow.issue_bindings ADD COLUMN grant_id uuid,
    ADD FOREIGN KEY(org_id,project_id,grant_id) REFERENCES codeflow.issue_device_grants;
ALTER TABLE codeflow.issue_deliveries ADD COLUMN grant_id uuid, ADD COLUMN device_id uuid,
    ADD FOREIGN KEY(org_id,project_id,grant_id) REFERENCES codeflow.issue_device_grants;

CREATE FUNCTION codeflow.require_issue_device_consent() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path=pg_catalog AS $body$
BEGIN
    SELECT grants.grant_id,grants.device_id INTO NEW.grant_id,NEW.device_id
    FROM codeflow.issue_bindings AS binding
    JOIN codeflow.issue_device_grants AS grants USING(org_id,project_id,binding_id,workflow_id,version_no,repository,installation,device_id,grant_id)
    WHERE binding.org_id=NEW.org_id AND binding.project_id=NEW.project_id AND binding.binding_id=NEW.binding_id
        AND binding.repository=NEW.repository AND binding.installation=NEW.installation AND binding.enabled
        AND grants.revoked_at IS NULL AND grants.issued_at<=clock_timestamp() AND grants.expires_at>clock_timestamp()
    FOR SHARE OF binding,grants;
    IF NOT FOUND THEN RAISE EXCEPTION 'device consent required' USING ERRCODE='CF001'; END IF;
    RETURN NEW;
END $body$;
CREATE TRIGGER require_issue_device_consent BEFORE INSERT ON codeflow.issue_deliveries
    FOR EACH ROW EXECUTE FUNCTION codeflow.require_issue_device_consent();
COMMIT;
