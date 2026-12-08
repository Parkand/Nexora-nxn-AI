\getenv runtime_password PGPASSWORD
CREATE ROLE cf_store_client LOGIN NOSUPERUSER NOBYPASSRLS PASSWORD :'runtime_password';
GRANT cf_test_worker TO cf_store_client;
SET ROLE cf_test_worker;
BEGIN;
SET LOCAL codeflow.org='00000000-0000-0000-0000-000000000001';
INSERT INTO codeflow.workflow_versions VALUES(
    '00000000-0000-0000-0000-000000000001','00000000-0000-0000-0000-000000000001',
    '00000000-0000-0000-0000-000000000070',1,'workspace','{"schemaVersion":1}','entry');
COMMIT;
