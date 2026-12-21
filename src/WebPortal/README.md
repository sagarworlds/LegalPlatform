# Legal Platform web portal

Angular 18 (standalone components, signals, lazy routes) with Tailwind CSS. It is a client of the platform's API gateway and
holds no business rules of its own: every service re-checks identity, tenant and role on each request.

## Run, build, test

```bash
npm install
npm start            # dev server on http://localhost:4200 (needs the gateway, see below)
npm run build        # production build into dist/web-portal
npm run test:ci      # Karma/Jasmine in headless Chrome, single run
```

Karma uses the `ChromeHeadlessCI` launcher from `karma.conf.js` (`--no-sandbox`, required in containers). Set `CHROME_BIN` to
point at a Chrome/Chromium binary if it is not found.

## Configuration

`src/environments/environment.ts` (development) and `environment.prod.ts` (production) provide:

| Setting | Meaning |
| --- | --- |
| `gatewayUrl` | Base URL of the gateway, without a trailing slash. Development: `http://localhost:5000`. **Set the production value before building.** |
| `devLogin` | Development only: pre-fills the sign-in form with the seeded administrator. Absent in production. |

## Structure

```
src/app/
  core/            auth service, interceptor, route guards, JWT decoding, error messages, API models
  core/api/        one typed client per backend area (cases, documents, workflows, search, audit, notifications, reports)
  features/        one folder per page: dashboard, cases, documents, workflows, search, audit, notifications, login
  shared/          error banner, id shortening pipe, validators (GUID check, safe return URL)
  testing/         helpers and fixtures for specs
```

- **Authentication**: `AuthService` signs in, keeps the tokens in `sessionStorage`, and exposes the user (id, name, organization,
  roles) read from the access token. `authInterceptor` adds the token to gateway calls only, and on a `401` refreshes it once
  (concurrent failures share one refresh) and repeats the call; if the refresh fails the session ends.
- **Routing**: every page except sign-in is behind `authGuard`; Audit is additionally behind `roleGuard`. The guards only avoid
  showing pages that would be refused. The services decide.
- **Errors**: `describeHttpError` turns a failed call into a sentence for the user (problem-details `detail`, validation
  fields, plain messages for a lost connection, rate limiting and server errors).
- **Downloads** go through `FileDownloader` after fetching the file with the bearer token (a plain link cannot send it).

## Tests

Specs sit next to the code they test. API services are checked against `HttpTestingController` (URL, method, body, query
string), components with stubbed API services, and `app.routes.spec.ts` runs the real route table and guards.
