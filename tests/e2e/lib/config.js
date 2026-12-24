'use strict';

const path = require('node:path');

const env = (name, fallback) => (process.env[name] !== undefined && process.env[name] !== '' ? process.env[name] : fallback);

/**
 * Everything the scenario needs to know about where the stack is and who it signs in as. Every address can be overridden
 * with an environment variable so the same scenario runs against a stack started by hand.
 */
module.exports = {
  portalUrl: env('PORTAL_URL', 'http://localhost:4200'),
  gatewayUrl: env('GATEWAY_URL', 'http://localhost:5000'),
  mailpitUrl: env('MAILPIT_URL', 'http://localhost:8025'),

  /** Screenshots and the JSON report are written here. */
  outDir: path.resolve(env('E2E_OUT_DIR', path.join(__dirname, '..', 'out'))),

  /** A Chromium or Chrome to drive instead of the one `playwright install` provides. */
  browserPath: env('E2E_BROWSER_PATH', ''),

  /** The process running the stack, if known: waiting stops as soon as it has exited instead of at the timeout. */
  stackPid: Number(env('E2E_STACK_PID', '0')),

  /** The AppHost's console log, if known: a resource it reports as failed to start ends the wait at once. */
  stackLog: env('E2E_STACK_LOG', ''),

  /** How long to wait for the whole stack to come up (images are pulled, services build their databases). */
  stackTimeoutMs: Number(env('E2E_STACK_TIMEOUT_MS', String(10 * 60 * 1000))),

  /** The administrator IdentityService seeds in Development (src/Services/IdentityService/appsettings.Development.json). */
  admin: { email: env('E2E_ADMIN_EMAIL', 'admin@legal.com'), password: env('E2E_ADMIN_PASSWORD', 'devpassword123') },

  /** The organization that administrator belongs to. */
  organizationId: '3fa85f64-5717-4562-b3fc-2c963f66afa6',

  /** An attorney in the administrator's organization, registered through the API before the browser starts. */
  attorney: { email: 'attorney@legal.com', password: 'Attorney#Pass123', firstName: 'Ada', lastName: 'Lovelace', roles: ['Attorney'] },

  /** A client of the administrator's organization, who may see only what is theirs. */
  client: { email: 'client@legal.com', password: 'Client#Pass123', firstName: 'Clara', lastName: 'Client', roles: ['Client'] },

  /** A user of a different organization, used to prove one tenant cannot see another's data. */
  outsider: {
    email: 'outsider@elsewhere.example',
    password: 'Outsider#Pass123',
    firstName: 'Olga',
    lastName: 'Outsider',
    roles: ['Attorney'],
    organizationId: '7d1c4e22-5b3a-4f0e-9c1d-0a6b8f2e9d10',
  },

  /** Routes the gateway proxies, with the service behind each (used to wait until every service answers). */
  routes: [
    { service: 'identityservice', path: '/api/v1/identity/login' },
    { service: 'userservice', path: '/api/v1/users/me' },
    { service: 'organizationservice', path: '/api/v1/organizations' },
    { service: 'documentservice', path: '/api/v1/documents' },
    { service: 'caseservice', path: '/api/v1/cases' },
    { service: 'workflowservice', path: '/api/v1/workflows/templates' },
    { service: 'notificationservice', path: '/api/v1/notifications' },
    { service: 'searchservice', path: '/api/v1/search' },
    { service: 'reportingservice', path: '/api/v1/reports/dashboard' },
    { service: 'auditservice', path: '/api/v1/audit' },
  ],
};
