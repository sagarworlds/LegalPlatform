'use strict';

/**
 * Drives the portal against the running stack: start the stack (dotnet run --project src/AppHost) and the built portal
 * (node serve-portal.js) first. See README.md. Exits 0 only when every step passed and the browser saw no errors the
 * scenario did not provoke on purpose.
 */
const { chromium } = require('playwright');
const api = require('./lib/api');
const config = require('./lib/config');
const { makeSampleFiles } = require('./lib/files');
const { Reporter } = require('./lib/report');
const { waitForStack } = require('./lib/stack');
const { createUi } = require('./lib/ui');
const { adminFlow } = require('./scenarios/admin');
const { attorneyFlow } = require('./scenarios/attorney');
const { clientFlow } = require('./scenarios/client');
const { isolationFlow } = require('./scenarios/isolation');
const { mailFlow } = require('./scenarios/mail');

/** Error responses the scenario causes on purpose; any other error response fails the run. */
const PROVOKED = [
  { method: 'POST', path: '/api/v1/identity/login', status: 401 }, // a wrong password
  { method: 'POST', path: '/api/v1/cases', status: 400 }, // a duplicate case number
  { method: 'GET', path: '/api/v1/cases', status: 401 }, // the injected 401 that forces a token refresh
];

async function main() {
  const reporter = new Reporter(config.outDir);
  const files = makeSampleFiles();
  const state = {};

  const up = await reporter.step('the stack is up and the administrator can sign in through the gateway', async () => {
    state.adminToken = await waitForStack();
  });
  const provisioned =
    up &&
    (await reporter.step('an attorney, a client and a user of another organization are provisioned through the API', async () => {
      state.attorneyId = await api.provisionUser(state.adminToken, config.attorney);
      state.clientId = await api.provisionUser(state.adminToken, config.client);
      state.outsiderId = await api.provisionUser(state.adminToken, config.outsider);
    }));
  if (!provisioned) {
    process.exitCode = reporter.finish();
    return;
  }

  const browser = await chromium.launch(config.browserPath ? { executablePath: config.browserPath } : {});
  try {
    const admin = await openUser(browser, reporter, 'admin');
    await adminFlow({ ...admin, reporter, files, state });

    await mailFlow({ reporter, state });
    await isolationFlow({ reporter, state });

    const attorney = await openUser(browser, reporter, 'attorney');
    await attorneyFlow({ ...attorney, reporter });

    const client = await openUser(browser, reporter, 'client');
    await clientFlow({ ...client, reporter, files, state });
  } finally {
    await browser.close();
  }

  process.exitCode = reporter.finish();
}

/** A browser session of its own (cookies and storage are not shared), watched for errors. */
async function openUser(browser, reporter, label) {
  const context = await browser.newContext({ viewport: { width: 1280, height: 900 }, acceptDownloads: true });
  const page = await context.newPage();
  page.setDefaultTimeout(20000);
  reporter.watch(page, label, PROVOKED);
  reporter.usePage(page);
  return { page, ui: createUi(page) };
}

main().catch((error) => {
  console.error(error);
  process.exit(2);
});
