# Local webhook API

The API listens on HTTPS loopback port 7443. Configure Kestrel's default certificate before starting it. With no opt-in the webhook route does not exist. Only liveness is exposed at `/health/live`; this does not certify database or Vault readiness.

One binding can be enabled per API process in this preview. Set these through trusted operator configuration:

- `Webhook__Enabled=true`
- `Webhook__Org`, `Webhook__Project`, `Webhook__Binding`: provisioned UUIDs matching an enabled database binding.
- `Webhook__VaultOrigin`: trusted HTTPS Vault origin without a path. The KV v2 mount is named `secret`.
- `Webhook__VaultTokenFile`: protected file readable by the API identity, containing a Vault token with read access only to this binding.
- `ConnectionStrings__Webhook`: connection for the scoped database service role. Do not use the integration fixture login in deployment.

The API reads the string field `webhookSecret` from the KV v2 record at `codeflow/{org}/{project}/github/{binding}`. It checks HMAC against the original request bytes. A valid signed `issues.opened` event posted to `/hooks/github/{binding}` returns 202 only after the run and delivery transaction commits. Neither the response nor the test report includes secret or issue contents.

The integration test uses a real loopback HTTP listener and PostgreSQL, with an in-process Vault contract fixture. It does not verify a Vault deployment, certificate provisioning, public ingress, GitHub installation, or Windows device consent. Keep external ingress disabled until required deployment and device policies are in place.
