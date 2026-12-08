\getenv runtime_password PGPASSWORD
CREATE ROLE cf_store_client LOGIN NOSUPERUSER NOBYPASSRLS PASSWORD :'runtime_password';
GRANT cf_test_worker TO cf_store_client;
SET ROLE cf_test_worker;
BEGIN;
SET LOCAL codeflow.org='00000000-0000-0000-0000-000000000001';
INSERT INTO codeflow.workflow_versions VALUES(
    '00000000-0000-0000-0000-000000000001','00000000-0000-0000-0000-000000000001',
    '00000000-0000-0000-0000-000000000070',1,'workspace','{"schemaVersion":1}','entry');
INSERT INTO codeflow.workflow_versions
    SELECT org_id,project_id,'00000000-0000-0000-0000-000000000071',1,'github',definition,entry_id FROM codeflow.workflow_versions
    WHERE workflow_id='00000000-0000-0000-0000-000000000070';
INSERT INTO codeflow.issue_bindings(org_id,project_id,binding_id,repository,installation,workflow_id,version_no,enabled)
    SELECT org_id,project_id,'00000000-0000-0000-0000-000000000072',22,33,workflow_id,version_no,true
    FROM codeflow.workflow_versions WHERE workflow_id='00000000-0000-0000-0000-000000000071';
INSERT INTO codeflow.issue_device_grants(org_id,project_id,binding_id,workflow_id,version_no,repository,installation,grant_id,device_id,expires_at)
    SELECT org_id,project_id,binding_id,workflow_id,version_no,repository,installation,
        '00000000-0000-0000-0000-000000000073','00000000-0000-0000-0000-000000000074',clock_timestamp()+interval '1 hour'
    FROM codeflow.issue_bindings;
UPDATE codeflow.issue_bindings AS binding SET grant_id=grants.grant_id,device_id=grants.device_id
    FROM codeflow.issue_device_grants AS grants WHERE binding.org_id=grants.org_id AND binding.project_id=grants.project_id
    AND binding.binding_id=grants.binding_id;
COMMIT;
