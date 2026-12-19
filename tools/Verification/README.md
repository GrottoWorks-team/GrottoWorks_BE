# Deployment verification tools

These are opt-in administrative checks, not application dependencies. They must
never be started by an API, migration, test runner or production container.
Business services continue to own and access only their own database.

Run from the repository root. The console requires the solution's .NET SDK and restored packages.
Keep credentials in the ignored local `.env` or process environment. Reports,
database dumps and decrypted archives belong outside Git.

## Read-only model and migration checks

Build the console with `dotnet build tools/Verification/Verification.csproj`.
Run `dotnet tools/Verification/bin/Debug/net10.0/Verification.dll model
<Service> <database>` to verify the frozen EF migration snapshot matches the
current model. `schema` checks actual columns, nullability and index names;
`migrate` applies pending migrations and requires none remain afterwards.

Database operations require `VERIFY_POSTGRES_PASSWORD` and
`VERIFY_POSTGRES_CLUSTER_ID`. Obtain the latter explicitly from the intended
container using `SELECT system_identifier::text FROM pg_control_system()`.
`VERIFY_POSTGRES_HOST`, `VERIFY_POSTGRES_PORT` and `VERIFY_POSTGRES_USER` default
to `localhost`, `15432`, `postgres`. The cluster check prevents accidentally
migrating a native PostgreSQL instance on port 5432. Always back up existing
databases and verify migrations against restored copies first.

`rollback ParishCoordination verify_parish_db` deliberately submits an invalid
internal foreign key through EF, then verifies that both business and planning
outbox rows rolled back. This command is restricted to that verification copy.

## Recovery checks

`decrypt <encrypted-file> <new-output-file> <expected-key-id>` uses
`GROTTOWORKS_BACKUP_KEY`; it refuses to overwrite an existing output. Restore
database dumps into newly created databases, then use `schema` to validate them.
`restore-objects <plaintext-archive> <new-bucket>` requires
`VERIFY_STORAGE_SECRET_KEY` (or legacy `VERIFY_MINIO_PASSWORD`; the access key
`VERIFY_STORAGE_ACCESS_KEY`/`VERIFY_MINIO_USER` defaults to `grottoworks`), permits
only a `grottoworks-restore-*` bucket, and checks each restored object against its
manifest SHA-256. Default target is local MinIO (`VERIFY_STORAGE_ENDPOINT`, default
`http://localhost:9000`), where the bucket must not exist yet. For Cloudflare R2 set
`VERIFY_STORAGE_PROVIDER=R2` and the R2 endpoint; the bucket must be created empty in
the dashboard first (see `docs/ops/cloudflare-r2.md`).

`replay-reporting-errors` and `replay-lifecycle-errors` are deliberately restricted
to the isolated vhost and two known queue pairs. They preserve original message
IDs/envelopes, require publisher confirmation, and acknowledge the error message
only after successful publication. Run only after deploying the corresponding
consumer fix. Never purge an error queue to make acceptance appear green.

Cleanup must enumerate exact session-owned containers, databases, buckets and
files. Preserve existing volumes, business pending/error events, audit history,
backup archives and the encryption key. Never use a global Docker prune.

## Community workflow HTTP end-to-end checks

`community-e2e.mjs` exercises the public Gateway against a disposable local stack:
community material estimates, unit boundaries, approval-backed supplements and
their remaining quantities, MO receipt, and the Leader/coordinator readiness workflow.
It creates test parishes/accounts through public APIs and never inserts database fixtures.
The checklist cases use optional inspection items so they do not need uploaded files.

Use a **new Compose project** with `community-e2e.compose.yml` after the normal
Compose files. The overlay replaces fixed container names, image names and published
ports; only the Gateway publishes a randomly assigned loopback port. Give this stack
its own environment file and generated credentials. Do not reuse a production stack
or production secrets. Keep the environment file and reports outside Git.

Example from the repository root (set `$e2eEnvFile` to that private environment file):

```powershell
docker compose -p gwcommunitye2e --env-file $e2eEnvFile -f docker-compose.yml -f docker-compose.override.yml -f tools/Verification/community-e2e.compose.yml up --build -d
$e2eGateway = docker compose -p gwcommunitye2e --env-file $e2eEnvFile -f docker-compose.yml -f docker-compose.override.yml -f tools/Verification/community-e2e.compose.yml port yarpapigateway 8080
$env:E2E_BASE_URL = 'http://' + $e2eGateway
$env:E2E_ENV_FILE = $e2eEnvFile
$env:E2E_ALLOW_WRITE = 'true'
$env:E2E_REPORT = '../outputs/community-e2e-results.json'
node tools/Verification/community-e2e.mjs
```

The private environment file needs `POSTGRES_USER`, `POSTGRES_PASSWORD`,
`RABBITMQ_DEFAULT_USER`, `RABBITMQ_DEFAULT_PASS`, `MINIO_ROOT_USER`,
`MINIO_ROOT_PASSWORD`, `JWT_SIGNING_KEY`, `SEED_ADMIN_PASSWORD`, and
`INTERNAL_API_KEY`. Wait until the Gateway and underlying services are ready before
running. Auth calls respect the real Gateway rate limit. Results contain test IDs,
counts and errors, never tokens or passwords. A passing HTTP suite does not replace
a browser/device check; report those separately.
