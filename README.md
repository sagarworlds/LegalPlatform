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
  Identity DB         Case DB          Document DB + MinIO   Workflow DB         Audit DB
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
- **YARP Reverse Proxy**: Exposes all services on a single port (`5000`) with CORS allowed for client development.
- **Centralized Rate Limiting**: Protects backend services using a `FixedWindowPolicy` mapping to max 100 requests per minute.
- **Zero-Trust JWT**: Microservices decode and validate JWT signatures locally using a shared cryptographical secret.

### 2. Document & Case Management
- **Hybrid Versioning**: DB metadata matches PostgreSQL while physical files store immutably in a local S3-compatible **MinIO** container. `GET /api/v1/documents?from=0&size=20` lists the tenant's documents (newest first, `size` capped at 100), each with its current version; `GET /api/v1/documents/{id}/versions` lists a document's history.
- **Timeline Forensics**: Cases maintain a chronological note feed capturing legal actions with user stamps.

### 3. Asynchronous Workflow Engine
- Approving a sequential workflow step updates statuses and emits RabbitMQ integration events.
- **Listing**: `GET /api/v1/workflows/instances?status=Pending&mine=true&from=0&size=20` lists the tenant's workflows. `mine=true` keeps only pending workflows whose current step is assigned to a role the caller holds, and every row carries `canAction` (pending and the caller holds the step's role), which is what the portal uses to decide whether to offer Approve/Reject.
- **Notification Routing**: Resolves events and dispatches database alerts, simulated emails (via **Mailpit**), or mock Slack hooks.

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
- **Joining an organization**: Registration is open, but placing a user in an organization is not. Only a `SystemAdmin`, or an `OrganizationAdmin` of that organization, may register a user into it (`POST /api/v1/identity/register` with `organizationId`). Everyone else gets an organization-less account until a `SystemAdmin` assigns one.
- **Administration** (`SystemAdmin` only): `PUT /api/v1/identity/users/{id}/roles` replaces a user's roles; `PUT /api/v1/identity/users/{id}/organization` assigns an organization. Tokens already issued keep their old roles until they expire.
- **Workflows**: Templates are private to a tenant and only `OrganizationAdmin`/`SystemAdmin` can create them. A step can only be approved or rejected by a user holding the role the step is assigned to.
- **Organizations & users**: `POST /api/v1/organizations` is `SystemAdmin` only; members read their own organization. A user can read and update their own profile; administrators can manage profiles in their organization.
- **JWT configuration**: `JwtSettings:Secret`, `Issuer` and `Audience` are required by every service and there are no built-in defaults; a missing value or a secret under 32 characters stops the service at startup. `ExpiryInMinutes` is optional (default 60). The committed `appsettings.json` value is a local-development key only; override it (for example with the `JwtSettings__Secret` environment variable) in any shared environment.
- **Audit events**: services record their audit trail through `IAuditPublisher` (`src/BuildingBlocks/Auditing`), which adds the service name and request details (IP, user agent, correlation id) to every event.
- **Development admin**: In the `Development` environment IdentityService seeds `admin@legal.com` / `devpassword123` as a `SystemAdmin` (see `src/Services/IdentityService/appsettings.Development.json`). Change or remove it for any shared environment.

### 7. Reliable Messaging
- **Transactional outbox**: Services that write to a database publish events through MassTransit's EF Core outbox. An event is stored in the service's own database by the same `SaveChanges` as the data it describes, then delivered to RabbitMQ in the background. A change and its events therefore commit or fail together, and a RabbitMQ outage no longer fails requests: the data is saved, the events wait in the outbox, and they are delivered when the broker is back.
- **Handler rule**: publish *before* the single `SaveChanges`, and call `SaveChanges` even when a handler only publishes (for example an audited download). An event that is published but never saved is never sent. The one exception is registration: ASP.NET Identity commits the account itself, so `UserRegistered` is staged right after it and a crash between the two commits would lose that event.
- **Inbox and idempotent consumers**: Each consumed message is recorded in an inbox table, so a redelivered message is not processed twice. Consumers are also idempotent on their own (audit records, metrics and profiles are keyed by the event or user id).
- **Retry and error queues**: A failing consumer is retried five times with exponential back-off (200 ms up to 30 s). A message that still fails is moved to `<queue>_error` in RabbitMQ instead of being lost; inspect and replay it from there. A notification that cannot be delivered (for example Mailpit is down) fails the message the same way.
- **One queue per service**: Queue names are prefixed with the service (`user-service-user-registered`, `notification-service-user-registered`). Without the prefix, services that each had a consumer of the same name shared one queue, and every event reached only one of them.
- **Search index**: `legal-items-v1` has an explicit mapping (tenant id and type are keywords). If you ran an earlier build, its `legal-index` index (dynamic mapping, where tenant filtering matched nothing) is no longer used and can be deleted.

### 8. Web Portal
- **Real sign-in**: The portal signs in against `POST /api/v1/identity/login`. Who you are, your roles and your organization are read from the access token the server issued; there is no role simulation and no registration form in the browser. The session lives in `sessionStorage` (it ends with the tab). When a call fails with `401` the portal refreshes the token once (concurrent failures share one refresh) and repeats the call; if the refresh fails it signs out. The token is only sent to the gateway.
- **Role-aware navigation**: Pages the user's roles cannot use are not offered (Audit Logs for `SystemAdmin`, `OrganizationAdmin`, `ComplianceOfficer`, `SecurityAuditor`; template creation for `SystemAdmin`/`OrganizationAdmin`). This is a convenience only: every service enforces the same rules and answers `403` regardless.
- **Pages**: Dashboard; Cases (list, create, timeline, add note); Documents (list, upload, version history, upload a new version, download current or any version); Workflows (My tasks / All / Pending / Approved / Rejected, start a workflow for a case or document, approve or reject with a comment) and Workflow templates; Search (type filter, "Load more"); Notifications (mark read); Audit trail (filters, paging, Refresh, Export CSV).
- **Errors**: Failures are shown in words (the service's own explanation for `400`/`403`/`409`/`503`, a plain message for an unreachable server or rate limiting) rather than a raw response.
- **Known limits**: A new case takes the client as a GUID (there is no client directory service yet), and the cases list is not paged.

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
- **Docker / Podman**: Required for hosting .NET Aspire containers (PostgreSQL, Redis, RabbitMQ, MinIO, Mailpit, Elasticsearch).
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

> **Database schema note:** services create their schema with `EnsureCreated` in Development, which never alters an existing database. If you keep a persistent Postgres volume, drop the databases once after pulling this change (Documents no longer have a `CurrentVersionId` column, workflow templates gained a `TenantId` column, the case-number unique index is now per tenant, and every service database gained the `OutboxMessage`, `OutboxState` and `InboxState` tables). The default Aspire containers are ephemeral, so a normal restart is enough.
