BEGIN;
CREATE TABLE codeflow.device_pairings (
    org_id uuid NOT NULL, project_id uuid NOT NULL, device_id uuid NOT NULL,
    challenge bytea NOT NULL CHECK(octet_length(challenge)=32),
    public_key bytea NOT NULL CHECK(octet_length(public_key) BETWEEN 64 AND 256),
    expires_at timestamptz NOT NULL DEFAULT(clock_timestamp()+interval '5 minutes'),
    confirmed_by uuid, confirmed_at timestamptz, revoked_at timestamptz,
    CHECK((confirmed_by IS NULL)=(confirmed_at IS NULL)),
    PRIMARY KEY(org_id,project_id,device_id),
    UNIQUE(org_id,project_id,challenge),
    FOREIGN KEY(org_id,project_id) REFERENCES codeflow.projects
);
ALTER TABLE codeflow.device_pairings ENABLE ROW LEVEL SECURITY;
ALTER TABLE codeflow.device_pairings FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant ON codeflow.device_pairings USING(org_id=nullif(current_setting('codeflow.org',true),'')::uuid)
    WITH CHECK(org_id=nullif(current_setting('codeflow.org',true),'')::uuid);

CREATE FUNCTION codeflow.require_paired_issue_device() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path=pg_catalog AS $body$
BEGIN
    PERFORM 1 FROM codeflow.device_pairings WHERE org_id=NEW.org_id AND project_id=NEW.project_id
        AND device_id=NEW.device_id AND confirmed_at IS NOT NULL AND revoked_at IS NULL FOR SHARE;
    IF NOT FOUND THEN RAISE EXCEPTION 'device not paired' USING ERRCODE='CF001'; END IF;
    RETURN NULL;
END $body$;
CREATE TRIGGER check_paired_issue_device AFTER INSERT ON codeflow.issue_deliveries
    FOR EACH ROW EXECUTE FUNCTION codeflow.require_paired_issue_device();
COMMIT;
