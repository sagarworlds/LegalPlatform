# Legal Platform Infrastructure

[![.NET](https://img.shields.io/badge/.NET-10-blue?logo=dotnet)](https://dotnet.microsoft.com/) [![Docker](https://img.shields.io/badge/Docker-%232496ED.svg?logo=docker&logoColor=white)](https://www.docker.com/) [![Node.js](https://img.shields.io/badge/Node.js-20.x-green?logo=node.js&logoColor=white)](https://nodejs.org/) [![Angular](https://img.shields.io/badge/Angular-18-red?logo=angular&logoColor=white)](https://angular.io/) [![RabbitMQ](https://img.shields.io/badge/RabbitMQ-orange?logo=rabbitmq&logoColor=white)](https://www.rabbitmq.com/) [![Elasticsearch](https://img.shields.io/badge/Elasticsearch-8.11.1-004970?logo=elastic&logoColor=white)](https://www.elastic.co/) [![PostgreSQL](https://img.shields.io/badge/PostgreSQL-15-blue?logo=postgresql&logoColor=white)](https://www.postgresql.org/) [![MinIO](https://img.shields.io/badge/MinIO-S3-orange?logo=minio&logoColor=white)](https://min.io/) [![Mailpit](https://img.shields.io/badge/Mailpit-smtp-9cf?logo=mailchimp&logoColor=white)](https://github.com/axllent/mailpit)

An enterprise-grade Legal Workflow and Document Management platform architecture orchestrated using **.NET Aspire**, backing microservices via event-driven pub/sub on **RabbitMQ**, search indexing [...] 

---

## Architecture Topology

```
                         +----------------------------------+
                         |       Gateway (YARP Proxy)       |
                         |          localhost:5000          |
                         +-----------------+----------------+
                                           |
    +-------------------+------------------+------------------+-------------------+
    |                   |                  |                  |                   |
  IdentityService    CaseService       DocumentService    WorkflowService      AuditService
    |                   |                  |                  |                   |
  Identity DB         Case DB          Document DB + S3      Workflow DB         Audit DB
    |                   |                  |                  |                   |
    +-------------------+------------------+------------------+-------------------+
                                           |
                                       RabbitMQ
                                     (Event Bus)
                                           |
             +-----------------------------+-----------------------------+
             |                             |                             |
     SearchService                 ReportingService             NotificationService
             |                             |                             |
       Elasticsearch                 Reporting DB                     Mailpit
```

---

## Key Features

### 1. Unified Gateway Routing & Security
- **YARP Reverse Proxy**: Exposes all services on a single port (`5000`) with CORS allowed for client development. The routes in `src/Gateway/appsettings.json` point at the Aspire resource names (`http://identityservice`), which the gateway resolves through service discovery from the `services__{name}__http__0` variables Aspire sets, so no ports are configured anywhere. A route whose service has no address answers `502`.
- **Per-client Rate Limiting**: Each client address gets its own fixed window of 100 requests per minute (with 10 more allowed to wait for the next window); a client over its limit gets `429` and other clients are unaffected. Tune it with the `RateLimiting` section (`PermitLimit`, `WindowSeconds`, `QueueLimit`); a value that cannot work stops the gateway at startup. Behind a reverse proxy or load balancer the gateway sees the proxy's address, so enable forwarded headers (`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`) or every client behind it shares one window.
- **Zero-Trust JWT**: Microservices decode and validate JWT signatures locally using a shared cryptographical secret.

### 2. Document & Case Management
- **Hybrid Versioning**: DB metadata matches PostgreSQL while physical files store immutably in a local S3-compatible container (the Versity S3 Gateway; MinIO no longer publishes images). `GET /api/v1/documents?from=0&size=20` lists the tenant's documents (newest first, `size` capped at 100), each with its current version; `GET /api/v1/documents/{id}/versions` lists a document's history.
- **Uploaded files**: at most 25 MB each (`413` otherwise). The content type is decided from the file name, not from what the sender claims: common office, PDF, text, mail, image, audio, video and ZIP files get their own type, and anything else is stored and served as `application/octet-stream`. Names are cleaned of paths, control and reserved characters and capped at 150 characters. Downloads are sent as attachments with `X-Content-Type-Options: nosniff`. When the object store cannot be reached the answer is `503`, and a version whose content is no longer stored answers `404`.
- **Cases**: `GET /api/v1/cases?from=0&size=20` lists the cases the caller may see (newest first, `size` capped at 100). A case number is unique within its organization regardless of letter case and surrounding space.
- **Timeline Forensics**: Cases maintain a chronological note feed capturing legal actions with user stamps.

### 3. Asynchronous Workflow Engine
- Approving a sequential workflow step updates statuses and emits RabbitMQ integration events.
- **Listing**: `GET /api/v1/workflows/instances?status=Pending&mine=true&from=0&size=20` lists the tenant's workflows. `mine=true` keeps only pending workflows whose current step is assigned to a role the caller holds, and every row carries `canAction` (pending and the caller holds the step's role), which is what the portal uses to decide whether to offer Approve/Reject.
- **One decision at a time**: if two people approve or reject the same workflow at the same moment, the first is saved and the other gets `409` with nothing written. Creating a template, starting a workflow, approving and rejecting are recorded in the audit trail, in the same save as the change itself.
- **Notification Routing**: Resolves events and dispatches database alerts, simulated emails (via **Mailpit**), or mock Slack hooks. `GET /api/v1/notifications?from=0&size=20` lists the caller's notices (newest first, `size` capped at 100) and `GET /api/v1/notifications/unread-count` counts the unread ones.

### 4. Search & Analytics
- **Fuzzy Search**: Multi-match queries powered by **Elasticsearch 8.11.1** (basic authentication enabled). Workflows, cases and documents are indexed from integration events (type filter: `Workflow`, `Case`, `Document`). Results are always limited to the caller's tenant; `GET /api/v1/search?q=...&type=...&from=0&size=20` pages with `size` capped at 100.
- **Read-Model Dashboard**: Eventual consistency metric aggregates (assigned vs completed workflow stats) queried from reporting DB. `workflowsAssigned` counts workflow *steps* that were assigned and `workflowsCompleted` counts workflows that finished (approved or rejected), so their ratio (`completionRate`) compares unlike things; the portal shows the two counts and not the rate.

### 5. Centralized Audit Trail
- **Immutable DbContext**: Database context rejects all updates/deletes in the application layer, guaranteeing write-once persistence.
- **Tamper Detection**: Computes a SHA-256 integrity hash of audit fields on insertion.
- **Forensic Access**: Server-side tenant-filtering checks caller role claims (`SystemAdmin` gets global scope; `ComplianceOfficer`, `SecurityAuditor` and `OrganizationAdmin` scope to their own tenant). Export actions are themselves audited.
- **Query and export**: `GET /api/v1/audit` takes `action`, `entityType`, `entityId`, `from` and `size` (default 100, at most 500). `POST /api/v1/audit/export` with `{ "format": "csv", ...filters }` returns a real RFC 4180 CSV file (`text/csv`); it is refused with `400` above 10,000 matching records (narrow the filters) or for any format other than `csv`. Cells that start with `=`, `+`, `-` or `@` are prefixed with `'` so a spreadsheet does not run them as formulas. Records reach the trail through the event bus, so an action (including the export itself) can take a moment to appear.

### 6. Roles, Tenancy & Access Rules
- **One role list**: `ServiceDefaults.Security.Roles` is the single source of truth (`SystemAdmin`, `OrganizationAdmin`, `ComplianceOfficer`, `SecurityAuditor`, `Attorney`, `Paralegal`, `Client`, `User`). IdentityService seeds all of them; every service authorizes against the same constants.
- **Tenant required**: Case, Document, Workflow, Notification, Reporting and Search require an `organizationId` claim. A token without one is answered with `403` rather than being treated as a shared "empty" tenant.
- **Who sees what** (within their organization; several roles add up):

  | Role | Cases and documents | Workflows and dashboard | Search |
  | --- | --- | --- | --- |
  | `SystemAdmin`, `OrganizationAdmin`, `Attorney`, `Paralegal` | read and change | yes | everything |
  | `ComplianceOfficer` | read only | read only, plus steps assigned to this role | everything |
  | `Client` | cases that record them as the client (read only, without the notes); documents they uploaded, which they may add to | no | only what they may open |
  | `SecurityAuditor`, `User` | no | no | no |

  A role that may not use an endpoint gets `403`; a record that is not the caller's to see answers `404`, as if it did not exist. Notices addressed to nobody in particular (a workflow step waiting) reach staff and compliance officers only. Documents are not linked to cases, so a client does not see what staff upload for them. The rules live in `ServiceDefaults.Security.RecordAccess`, and `RoleAccessTests` checks each endpoint of the case, document, workflow, notification, reporting and search services against every role.
- **Joining an organization**: Registration is open, but placing a user in an organization is not. Only a `SystemAdmin`, or an `OrganizationAdmin` of that organization, may register a user into it (`POST /api/v1/identity/register` with `organizationId`). Everyone else gets an organization-less account until a `SystemAdmin` assigns one.
- **Sign-in lockout**: five failed sign-ins in a row pause password sign-in for the account for 15 minutes. Attempts are counted before the password is checked, so sending guesses in parallel does not get more of them checked. A locked account gets the same `401` as a wrong password (the audit trail records the real reason), it opens again by itself, and sessions already signed in keep working. The settings are in `IdentityRules`.
- **Sessions**: a refresh token works once, and a session ends seven days after the password was last typed.
- **Administration** (`SystemAdmin` only): `PUT /api/v1/identity/users/{id}/roles` replaces a user's roles; `PUT /api/v1/identity/users/{id}/organization` assigns an organization. Tokens already issued keep their old roles until they expire.
- **Workflows**: Templates are private to a tenant and only `OrganizationAdmin`/`SystemAdmin` can create them. A step can be given to a staff role or to `ComplianceOfficer`, and only a user holding that role can approve or reject it.
- **Organizations & users**: `POST /api/v1/organizations` is `SystemAdmin` only; members read their own organization. A tenant id is unique regardless of letter case and surrounding space. A user can read and update their own profile; administrators can manage profiles in their organization. A new organization and every profile update are recorded in the audit trail; a profile update lists the names of the changed fields, not their values.
- **JWT configuration**: every service needs `JwtSettings:Secret`, `Issuer` and `Audience`; a missing value or a secret under 32 characters stops the service at startup. `Issuer` and `Audience` are not secret and have working values in each `appsettings.json`; `ExpiryInMinutes` is optional (default 60). **The signing secret is deliberately not in `appsettings.json`.** This repository is public, and a key committed in the file that every environment loads is a key a deployment that forgot to override it would run with, letting anyone mint tokens. Only `appsettings.Development.json` carries a key, which is public and must never be used anywhere else; every other environment must supply `JwtSettings__Secret` (at least 32 random characters, the same value in every service). `CommittedConfigurationTests` fails if a credential is committed in a base settings file.
- **Audit events**: services record their audit trail through `IAuditPublisher` (`src/BuildingBlocks/Auditing`), which adds the service name and request details (IP, user agent, correlation id) to every event.
- **Development admin**: In the `Development` environment IdentityService seeds `admin@legal.com` / `devpassword123` as a `SystemAdmin` (see `src/Services/IdentityService/appsettings.Development.json`). Change or remove it for any shared environment. The same goes for every other value in the Development settings files and in the AppHost containers (the signing key, the MinIO and Elasticsearch passwords): they are public by design and for local use only.

### 7. Reliable Messaging
- **Transactional outbox**: Services that write to a database publish events through MassTransit's EF Core outbox. An event is stored in the service's own database by the same `SaveChanges` as the data it describes, then delivered to RabbitMQ in the background. A change and its events therefore commit or fail together, and a RabbitMQ outage no longer fails requests: the data is saved, the events wait in the outbox, and they are delivered when the broker is back.
- **Handler rule**: publish *before* the single `SaveChanges`, and call `SaveChanges` even when a handler only publishes (for example an audited download). An event that is published but never saved is never sent. The one exception is registration: ASP.NET Identity commits the account itself, so `UserRegistered` is staged right after it and a crash between the two commits would lose that event.
- **Inbox and idempotent consumers**: Each consumed message is recorded in an inbox table, so a redelivered message is not processed twice. Consumers are also idempotent on their own (audit records, metrics and profiles are keyed by the event or user id).
- **Retry and error queues**: A failing consumer is retried five times with exponential back-off (200 ms up to 30 s). A message that still fails is moved to `<queue>_error` in RabbitMQ instead of being lost; inspect and replay it from there. A notification that cannot be delivered (for example Mailpit is down) fails the message the same way.
- **One queue per service**: Queue names are prefixed with the service (`user-service-user-registered`, `notification-service-user-registered`). Without the prefix, services that each had a consumer of the same name shared one queue, and every event reached only one of them.
- **Search index**: `legal-items-v1` has an explicit mapping (tenant id, type and owner id are keywords). SearchService adds the owner field to an index from an earlier build; items indexed before then have no owner, so clients do not find them until they change. If you ran an earlier build, its `legal-index` index (dynamic mapping, where tenant filtering matched nothing) is no longer used and can be deleted.

### 8. Web Portal
- **Real sign-in**: The portal signs in against `POST /api/v1/identity/login`. Who you are, your roles and your organization are read from the access token the server issued; there is no role simulation and no registration form in the browser. The session lives in `sessionStorage` (it ends with the tab). When a call fails with `401` the portal refreshes the token once (concurrent failures share one refresh) and repeats the call; if the refresh fails it signs out. The token is only sent to the gateway.
- **Role-aware navigation**: Pages, forms and buttons the user's roles cannot use are not offered, following the table above (Audit Logs for `SystemAdmin`, `OrganizationAdmin`, `ComplianceOfficer`, `SecurityAuditor`). Opening a closed page lands on the first one the role can use. This is a convenience only: every service enforces the same rules and answers `403` regardless.
- **Pages**: Dashboard; Cases (list, create, timeline, add note); Documents (list, upload, version history, upload a new version, download current or any version); Workflows (My tasks / All / Pending / Approved / Rejected, start a workflow for a case or document, approve or reject with a comment) and Workflow templates; Search (type filter, "Load more"); Notifications (mark read); Audit trail (filters, paging, Refresh, Export CSV).
- **Errors**: Failures are shown in words (the service's own explanation for `400`/`403`/`409`/`413`/`503`, a plain message for an unreachable server or rate limiting) rather than a raw response.
- **Long lists**: the case, document and notification pages show 20 at first and add more with "Load more". The workflow form reads every page, so any case or document can be chosen.
- **Known limits**: A new case takes the client as a GUID (there is no client directory service yet).

### 9. Database Schema & Migrations
- **Migrations, in every environment**: Each service's schema comes from the EF Core migrations compiled into it (`src/Services/*/Migrations`). A service applies its pending migrations when it starts, creating the database first if needed, and logs what it applied. `EnsureCreated`, used before, created nothing outside Development and could never change an existing database. EF Core takes a lock while migrating, so several instances starting at once are safe.
- **Migrating separately**: Set `Database:MigrateOnStartup=false` (environment variable `Database__MigrateOnStartup`) to skip the startup migration when your deployment applies migrations as its own step. Any value other than `true`/`false` stops the service instead of being guessed.
- **Changing a model**: Add a migration in the same change, from the repository root (`dotnet tool restore` installs the pinned `dotnet-ef`). The tool starts the service to find its context, so give it the connection strings (nothing is contacted while scaffolding):
  ```powershell
  dotnet tool restore
  ${env:ConnectionStrings__case-db} = "Host=localhost;Database=case_db;Username=postgres;Password=x"
  ${env:ConnectionStrings__rabbitmq} = "amqp://guest:guest@localhost:5672"
  dotnet ef migrations add AddSomething --project src/Services/CaseService --startup-project src/Services/CaseService --context CaseDbContext --output-dir Migrations
  ```
  The connection string key is the database's Aspire name (`audit-db`, `case-db`, `document-db`, `identity-db`, `notification-db`, `organization-db`, `reporting-db`, `user-db`, `workflow-db`). For Identity pass `--context IdentityService.Infrastructure.IdentityDbContext`, because ASP.NET Identity has a type with the same short name. `MigrationsTests` fails if a model changes without a migration.
- **Upgrading existing data**: the migrations that make case numbers and tenant ids unique regardless of letter case fill the new columns from the rows already there. If two of them differ only by letter case or surrounding space, the migration fails, changes nothing, and the service does not start. Find such rows, rename one of each pair, then start it again:
  ```sql
  -- in case_db
  SELECT "TenantId", upper(btrim("CaseNumber", E' \t\r\n')), count(*) FROM "Cases" GROUP BY 1, 2 HAVING count(*) > 1;
  -- in organization_db
  SELECT upper(btrim("TenantId", E' \t\r\n')), count(*) FROM "Organizations" GROUP BY 1 HAVING count(*) > 1;
  ```
- **Databases made by older builds**: A database created by the old `EnsureCreated` code has tables but no migration history, so the service stops at startup with a message saying so. Drop that database once and start again. (The default Aspire containers are ephemeral, so a normal restart already gives you fresh databases.)
- **First administrator in production**: Identity always seeds the roles, but it only creates an administrator when `BootstrapAdmin` is configured, which `appsettings.Development.json` does. For the first start of a real deployment supply `BootstrapAdmin__Email` and `BootstrapAdmin__Password` (and optionally `BootstrapAdmin__OrganizationId`), then remove them.

### 10. Configuration reference
Each service checks its settings when it starts and stops with a message naming the missing key, rather than running on a default. Environment variables use `__` for `:` (`JwtSettings__Secret` is `JwtSettings:Secret`). Under Aspire the connection strings and service addresses are set for you; the rest is yours to supply outside Development, where `appsettings.Development.json` provides local values.

| Setting | Used by | Outside Development |
| --- | --- | --- |
| `JwtSettings__Secret` | every service | **required**: at least 32 random characters, identical in every service |
| `JwtSettings__Issuer`, `JwtSettings__Audience`, `JwtSettings__ExpiryInMinutes` | every service | optional: defaults in `appsettings.json` / 60 minutes |
| `ConnectionStrings__<name>-db` (for example `case-db`) | the services with a database | **required**: Aspire sets it |
| `ConnectionStrings__rabbitmq` | every service that publishes or consumes events | **required**: Aspire sets it; there is no localhost fallback |
| `ConnectionStrings__minio`, `Storage__AccessKey`, `Storage__SecretKey` | DocumentService | **required**: an S3-compatible store |
| `ConnectionStrings__elasticsearch` | SearchService | **required** |
| `Elasticsearch__Username`, `Elasticsearch__Password` | SearchService | only when the cluster has security on; set both or neither |
| `BootstrapAdmin__Email`, `BootstrapAdmin__Password`, `BootstrapAdmin__OrganizationId` | IdentityService | first start only |
| `ConnectionStrings__mailpit__host`, `ConnectionStrings__mailpit__port` | NotificationService | optional: `localhost:1025`, SMTP without authentication |
| `Database__MigrateOnStartup` | the services with a database | optional: `true` |
| `RateLimiting__PermitLimit`, `RateLimiting__WindowSeconds`, `RateLimiting__QueueLimit` | Gateway | optional: 100 per 60 seconds, 10 queued |
| `services__<resource>__http__0` | Gateway | **required**: Aspire sets it |

---

## Scaffolding Layout

```
 d:\Study\LegalPlatefomInfrastucture\
 ├── src/
 │    ├── AppHost/               # .NET Aspire Orchestration Host
 │    ├── ServiceDefaults/       # Shared Resilience, Diagnostics, Exception Handler
 │    ├── Gateway/               # YARP Proxy and rate limiting configuration
 │    ├── BuildingBlocks/
 │    │    ├── Auditing/         # IAuditPublisher: one place that builds audit events
 │    │    ├── Contracts/        # Integration Event definitions
 │    │    ├── EventBus/         # MassTransit RabbitMQ wrappers
 │    │    ├── Persistence/      # Applies each service's EF Core migrations at startup
 │    │    └── SharedKernel/     # AggregateRoot, Entity, and ValueObject patterns
 │    ├── Services/
 │    │    ├── IdentityService/  # Users Authentication (Identity, JWT tokens)
 │    │    ├── UserService/      # User context registry
 │    │    ├── OrganizationService/ # Tenants configuration
 │    │    ├── DocumentService/  # S3 File upload and version archiving
 │    │    ├── CaseService/      # Legal cases timelines
 │    │    ├── WorkflowService/  # Approval state stepping
 │    │    ├── NotificationService/# Extensible Slack/SMTP mail simulation
 │    │    ├── SearchService/    # Elasticsearch fuzzy queries
 │    │    ├── ReportingService/ # Event-driven dashboard statistics
 │    │    └── AuditService/     # Append-only forensic database logs
 │    └── WebPortal/             # Angular 18 + Tailwind CSS Admin Portal
 └── tests/
      ├── Identity.Tests/        # JWT Authentication unit tests
      ├── ServiceEndpoints.Tests/# Endpoint tests on in-memory SQLite: persistence, JSON, tenancy, roles
      └── IntegrationTests/      # WebApplicationFactory gateway routing tests
      (the portal's own Karma/Jasmine specs live next to its code in src/WebPortal/src/app)
```

---

## Local Setup & Run Instructions

### Prerequisites
- **Node.js**: v20.x installed.
- **Docker / Podman**: Required for hosting .NET Aspire containers (PostgreSQL, Redis, RabbitMQ, Versity S3 Gateway, Mailpit, Elasticsearch).
- **.NET SDK**: .NET 10 installed.

### Step 1: Run the Backend Orchestrator
1. Open a terminal at the root directory.
2. Build the solution:
   ```powershell
   dotnet build
   ```
3. Run the AppHost project:
   ```powershell
   dotnet run --project src/AppHost/AppHost.csproj
   ```
4. This launches the Aspire Developer Dashboard listing all containers and endpoints.

### Step 2: Run the Web Portal
1. Navigate to the portal directory:
   ```powershell
   cd src/WebPortal
   ```
2. Install dependencies (if needed):
   ```powershell
   npm install
   ```
3. Launch the development server:
   ```powershell
   npm start
   ```
4. Open [http://localhost:4200](http://localhost:4200). The sign-in form is pre-filled in development with the seeded administrator (`admin@legal.com` / `devpassword123`). To see what other roles can do, have a `SystemAdmin` register a user and assign roles (`PUT /api/v1/identity/users/{id}/roles` and `/organization`, see section 6) and sign in as that user.

The portal talks to the gateway at the address in `src/WebPortal/src/environments/environment.ts` (`gatewayUrl`, default `http://localhost:5000`). Set `gatewayUrl` in `environment.prod.ts` before a production build (`npm run build`).

### Step 3: Running Tests
Run all unit and integration tests:
```powershell
dotnet test
```
Run the portal's tests (headless Chrome, no watch mode):
```powershell
cd src/WebPortal
npm run test:ci
```
`test:ci` uses a `ChromeHeadlessCI` launcher (`karma.conf.js`) that starts Chrome with `--no-sandbox`, which containers and CI runners need; set `CHROME_BIN` if Chrome is not on the default path.

> **Database schema note:** services build their schema with EF Core migrations (see section 9). If you keep a persistent Postgres volume that an earlier build created with `EnsureCreated`, drop those databases once; the service tells you so at startup. The default Aspire containers are ephemeral, so a normal restart is enough.
