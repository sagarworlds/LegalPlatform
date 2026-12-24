# End-to-end browser test

Drives the portal in a real browser against the whole platform: PostgreSQL, RabbitMQ, S3-compatible storage, Elasticsearch and Mailpit in
containers, every service, and the YARP gateway, all started by the Aspire AppHost. CI runs it on every push
(`.github/workflows/e2e.yml`).

It covers signing in and out, a forced token refresh, cases, document versions with byte-for-byte downloads, a workflow from
template to approval and rejection across two roles, the dashboard and notifications (fed through RabbitMQ), the audit trail
with its CSV export, search against the real Elasticsearch index, tenant isolation, what a client can and cannot see, the
welcome email in Mailpit, and a phone-width layout. A step fails when an assertion fails, and the run fails as well when the browser sees an error response
or console error the scenario did not provoke on purpose.

## Run it locally

Needs Docker and the .NET SDK from `global.json`. The scenario expects **fresh databases** (it starts from "no cases yet");
the AppHost's containers are ephemeral, so a restart is enough.

```bash
# 1. the stack (leave running); the limit is raised because the test makes many requests from one address
Gateway__PermitLimit=2000 PgAdmin__Enabled=false dotnet run --project src/AppHost

# 2. the portal, in another terminal
(cd src/WebPortal && npm ci && npm run build -- --configuration development)

# 3. the test
cd tests/e2e
npm ci
npx playwright install chromium
npm run wait                 # until every service, Elasticsearch and Mailpit answer
node serve-portal.js &       # serves the built portal on http://localhost:4200
npm test
```

Screenshots and `report.json` are written to `tests/e2e/out`.

## Settings

| Variable | Default |
| --- | --- |
| `PORTAL_URL` | `http://localhost:4200` |
| `GATEWAY_URL` | `http://localhost:5000` |
| `MAILPIT_URL` | `http://localhost:8025` |
| `E2E_OUT_DIR` | `tests/e2e/out` |
| `E2E_BROWSER_PATH` | the browser `playwright install` provides |
| `E2E_STACK_TIMEOUT_MS` | 600000 |
| `E2E_ADMIN_EMAIL`, `E2E_ADMIN_PASSWORD` | the Development administrator |

The addresses the gateway is expected at, and the routes waited for, are in `lib/config.js`.
