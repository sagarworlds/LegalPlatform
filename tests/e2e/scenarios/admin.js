'use strict';

const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const config = require('../lib/config');
const { eventually } = require('../lib/sleep');

/**
 * The administrator's session: sign-in, cases, documents with versions and downloads, a workflow from template to approval and
 * rejection, the dashboard, notifications, the audit trail with its CSV export, search against the real Elasticsearch
 * index, a forced token refresh, and sign-out.
 *
 * Several of these depend on events travelling through RabbitMQ into another service's database (dashboard figures,
 * notifications, the Export record in the audit trail) or into the Elasticsearch index (search), so those steps wait for the
 * result instead of assuming it is there.
 */
async function adminFlow({ page, ui, reporter, files, state }) {
  const { step } = reporter;
  const clientId = crypto.randomUUID();

  // ---- sign-in -------------------------------------------------------------------------------------------------------
  await step('signed-out visit to /cases goes to sign-in and remembers the page', async () => {
    await page.goto(`${config.portalUrl}/cases`);
    await page.waitForURL(/\/login\?returnUrl=%2Fcases/);
    await ui.shot('01-login');
  });

  await step('a wrong password shows "Incorrect email or password." and stays on sign-in', async () => {
    await ui.signIn(config.admin.email, 'not-the-password');
    await page.locator('[role=alert]').waitFor();
    assert.match(await ui.text('[role=alert]'), /Incorrect email or password\./);
    assert.match(page.url(), /\/login/);
  });

  await step('the right password signs in and returns to /cases; the header shows the real identity', async () => {
    await ui.signIn(config.admin.email, config.admin.password);
    await page.waitForURL(`${config.portalUrl}/cases`);
    const header = await ui.text('header');
    assert.match(header, /System Administrator/);
    assert.equal(await ui.text('[data-testid=user-roles]'), 'SystemAdmin, User');
    assert.match(header, /org 3fa85f64/);
    const nav = (await page.locator('nav a').allTextContents()).map((s) => s.trim());
    assert.ok(nav.includes('Audit Logs'), `an administrator should be offered Audit Logs, got: ${nav}`);
  });

  // ---- cases ---------------------------------------------------------------------------------------------------------
  await step('cases: empty to begin with, and the lawyer defaults to the signed-in user', async () => {
    await page.locator('[data-testid=empty]').waitFor();
    assert.match(await page.inputValue('#case-lawyer'), /^[0-9a-f-]{36}$/);
    await ui.shot('02-cases-empty');
  });

  await step('cases: a client id that is not a GUID is refused before any request is made', async () => {
    await page.fill('#case-title', 'Acme v. Roadrunner');
    await page.fill('#case-number', 'CASE-2026-001');
    await page.fill('#case-client', 'client-42');
    await page.click('button:has-text("Create case")');
    assert.match(await ui.text('[role=alert]'), /valid GUID/);
  });

  await step('cases: a case is created, listed, and opened with its timeline', async () => {
    await page.fill('#case-description', 'Contract dispute over delivery terms');
    await page.fill('#case-client', clientId);
    await page.fill('#case-deadline', '2027-03-15');
    await page.click('button:has-text("Create case")');
    await ui.waitRows('[data-testid=case-row]', 1);
    await page.locator('#timeline').waitFor();
    assert.match(await ui.text('#timeline'), /Acme v\. Roadrunner/);
    assert.ok((await page.locator('[data-testid=timeline] li').count()) >= 1, 'creating a case should put an entry on its timeline');
    reporter.note(`initial timeline entry: ${await ui.text('[data-testid=timeline] li')}`);
  });

  await step('cases: a note is added and appears on the timeline', async () => {
    const before = await page.locator('[data-testid=timeline] li').count();
    await page.fill('#case-note', 'Called the client about delivery dates');
    await page.click('button:has-text("Add")');
    await page.waitForFunction((n) => document.querySelectorAll('[data-testid=timeline] li').length === n + 1, before);
    assert.match(await ui.text('[data-testid=timeline]'), /Called the client/);
    await ui.shot('03-case-detail');
  });

  await step('cases: a duplicate case number is refused with the server\'s reason', async () => {
    await page.fill('#case-title', 'Duplicate');
    await page.fill('#case-number', 'CASE-2026-001');
    await page.fill('#case-client', clientId);
    await page.click('button:has-text("Create case")');
    await page.locator('[role=alert]').waitFor();
    assert.match(await ui.text('[role=alert]'), /already in use/);
    assert.equal(await page.locator('[data-testid=case-row]').count(), 1, 'the duplicate must not have been created');
  });

  await step('cases: the API now lists the case (remembered for later steps)', async () => {
    const { request } = require('../lib/api');
    const cases = await request('GET', '/api/v1/cases', { token: state.adminToken });
    assert.equal(cases.status, 200);
    state.caseId = cases.json.find((c) => c.caseNumber === 'CASE-2026-001')?.id;
    assert.ok(state.caseId, 'CASE-2026-001 should be listed');
  });

  // ---- documents (real S3 storage) -----------------------------------------------------------------------------------------
  await step('documents: uploading creates version 1, shows it, and shows the SHA-256 of the bytes that were sent', async () => {
    await ui.navTo('Documents');
    await page.locator('[data-testid=empty]').waitFor();
    await page.fill('#doc-title', 'Engagement letter');
    await page.selectOption('#doc-category', 'Contract');
    await page.setInputFiles('#doc-file', files.engagementV1.path);
    await page.click('button:text-is("Upload")');
    await ui.waitRows('[data-testid=versions] li', 1);
    const versions = await ui.text('[data-testid=versions]');
    assert.ok(versions.includes(files.engagementV1.name), `version 1 not shown: ${versions}`);
    assert.ok(versions.includes(`sha256 ${files.engagementV1.sha256.slice(0, 16)}`), `the hash of the uploaded file is not shown: ${versions}`);
    assert.equal(await page.inputValue('#doc-title'), '', 'the form should be cleared');
    await ui.shot('04-documents-v1');
  });

  await step('documents: a new version is uploaded with a change comment', async () => {
    await page.setInputFiles('#version-file', files.engagementV2.path);
    await page.fill('#version-comment', 'Fixed clause 4');
    await page.click('button:has-text("Upload version")');
    await ui.waitRows('[data-testid=versions] li', 2);
    const versions = await ui.text('[data-testid=versions]');
    assert.ok(versions.includes('Fixed clause 4') && versions.includes('Version 2'), `version 2 not shown: ${versions}`);
    await ui.shot('05-documents-v2');
  });

  await step('documents: "Download current" delivers exactly the version 2 bytes under the version 2 file name', async () => {
    const [download] = await Promise.all([page.waitForEvent('download'), page.click('button:has-text("Download current")')]);
    assert.equal(download.suggestedFilename(), files.engagementV2.name);
    assert.ok(fs.readFileSync(await download.path()).equals(files.engagementV2.bytes), 'the downloaded bytes differ from version 2');
  });

  await step('documents: downloading the older version delivers the version 1 bytes', async () => {
    const olderVersion = page.locator('[data-testid=versions] li').filter({ hasText: 'Version 1' });
    const [download] = await Promise.all([page.waitForEvent('download'), olderVersion.locator('button:has-text("Download")').click()]);
    assert.equal(download.suggestedFilename(), files.engagementV1.name);
    assert.ok(fs.readFileSync(await download.path()).equals(files.engagementV1.bytes), 'the downloaded bytes differ from version 1');
  });

  await step('documents: a second document is added and both are listed', async () => {
    await page.fill('#doc-title', 'NDA');
    await page.setInputFiles('#doc-file', files.nda.path);
    await page.click('button:text-is("Upload")');
    await ui.waitRows('[data-testid=document-row]', 2);
  });

  await step('documents: submitting without a file shows a message', async () => {
    await page.fill('#doc-title', 'No file');
    await page.click('button:text-is("Upload")');
    assert.match(await ui.text('[role=alert]'), /A title and a file are required\./);
    await page.fill('#doc-title', '');
  });

  // ---- workflows -----------------------------------------------------------------------------------------------------
  await step('workflows: the administrator creates a two-step template (SystemAdmin, then Attorney)', async () => {
    await ui.navTo('Workflows');
    await page.locator('a:has-text("Manage templates")').click();
    await page.locator('#tpl-name').waitFor();
    await page.fill('#tpl-name', 'Contract review');
    await page.fill('#tpl-description', 'Admin review, then attorney sign-off');
    await page.fill('#step-name-0', 'Admin review');
    await page.selectOption('#step-role-0', 'SystemAdmin');
    await page.fill('#step-days-0', '2');
    await page.click('button:has-text("Add step")');
    await page.fill('#step-name-1', 'Attorney sign-off');
    await page.selectOption('#step-role-1', 'Attorney');
    await page.fill('#step-days-1', '3');
    await page.click('button:has-text("Create template")');
    await page.locator('[data-testid=template]').waitFor();
    const card = await ui.text('[data-testid=template]');
    assert.ok(card.includes('1. Admin review') && card.includes('2. Attorney sign-off') && card.includes('Attorney'), `template card: ${card}`);
    await ui.shot('06-templates');
  });

  await step('workflows: a workflow is started about the case and waits on the administrator\'s step', async () => {
    await page.locator('a:has-text("Back to workflows")').click();
    await page.locator('#wf-template').waitFor();
    await page.selectOption('#wf-template', { label: 'Contract review (2 steps)' });
    await page.waitForFunction(() => document.querySelectorAll('#wf-entity option').length > 1);
    await page.selectOption('#wf-entity', { index: 1 });
    await page.click('button:has-text("Start workflow")');
    await page.locator('#wf-detail').waitFor();
    assert.equal(await page.locator('button:text-is("Approve")').count(), 1, 'the administrator should be able to decide step 1');
    await ui.waitRows('[data-testid=workflow-row]', 1);
    assert.match(await ui.text('[data-testid=workflow-row]'), /your decision/);
    await ui.shot('07-workflow-started');
  });

  await step('workflows: approving step 1 moves it to the Attorney step, which the administrator cannot decide', async () => {
    await page.fill('#wf-comments', 'Looks fine to me');
    await page.click('button:text-is("Approve")');
    await page.waitForFunction(() => !document.querySelector('button.btn-primary.flex-1'));
    assert.match(await ui.text('[data-testid=history]'), /Looks fine to me/);
    assert.equal(await page.locator('button:text-is("Reject")').count(), 0, 'Reject should not be offered for a step of another role');
    await page.getByRole('tab', { name: 'My tasks' }).click();
    await page.locator('[data-testid=empty]').waitFor();
    assert.equal(await ui.text('[data-testid=empty]'), 'Nothing is waiting for you.');
    await page.getByRole('tab', { name: 'All' }).click();
    await ui.waitRows('[data-testid=workflow-row]', 1);
    const row = await ui.text('[data-testid=workflow-row]');
    assert.ok(row.includes('Attorney sign-off') && !row.includes('your decision'), `workflow row: ${row}`);
    await ui.shot('08-workflow-all');
  });

  await step('workflows: another workflow about a document is started and rejected', async () => {
    await page.selectOption('#wf-template', { label: 'Contract review (2 steps)' });
    await page.selectOption('#wf-entity-type', 'Document');
    await page.waitForFunction(() => [...document.querySelectorAll('#wf-entity option')].some((o) => o.textContent.includes('NDA')));
    await page.selectOption('#wf-entity', { label: 'NDA' });
    await page.click('button:has-text("Start workflow")');
    await page.locator('#wf-detail').waitFor();
    await page.fill('#wf-comments', 'Wrong clause');
    await page.click('button:text-is("Reject")');
    await page.waitForFunction(() => document.querySelector('#wf-detail + .badge')?.textContent.trim() === 'Rejected');
    await page.getByRole('tab', { name: 'Rejected' }).click();
    // The rows of the previous tab stay until the new list arrives, so wait for a list that only the filter can produce.
    await page.waitForFunction(() => {
      const rows = [...document.querySelectorAll('[data-testid=workflow-row]')];
      return rows.length === 1 && rows[0].querySelector('.badge')?.textContent.trim() === 'Rejected';
    });
  });

  // ---- dashboard and notifications (fed by events through RabbitMQ) -------------------------------------------------------
  await step('dashboard: shows the workflow counts once the Reporting service has consumed the events', async () => {
    await ui.navTo('Dashboard');
    const counts = await eventually(
      'the finished-workflow count to reach 1',
      async () => {
        await page.reload();
        await page.locator('[data-testid=assigned]').waitFor();
        const assigned = Number(await ui.text('[data-testid=assigned]'));
        const completed = Number(await ui.text('[data-testid=completed]'));
        return completed >= 1 ? { assigned, completed } : null;
      },
      { timeoutMs: 60000, intervalMs: 1500 },
    );
    reporter.note(`dashboard: ${counts.assigned} step(s) assigned, ${counts.completed} workflow(s) finished`);
    await ui.shot('09-dashboard');
  });

  await step('notifications: the Notification service has created them, and an unread one can be marked read', async () => {
    await ui.navTo('Notifications');
    await eventually(
      'notifications to arrive',
      async () => {
        await page.reload();
        await page.locator('[data-testid=unread]').waitFor();
        return (await page.locator('[data-testid=notification]').count()) > 0;
      },
      { timeoutMs: 60000, intervalMs: 1500 },
    );
    const unread = Number((await ui.text('[data-testid=unread]')).split(' ')[0]);
    reporter.note(`notifications: ${await page.locator('[data-testid=notification]').count()} listed, ${unread} unread`);
    assert.ok(unread > 0, 'workflow events should have produced unread notifications');
    await page.locator('[data-testid=notification] button:has-text("Mark read")').first().click();
    await page.waitForFunction((u) => Number(document.querySelector('[data-testid=unread]').textContent.split(' ')[0]) === u - 1, unread);
    await ui.shot('10-notifications');
  });

  // ---- audit ---------------------------------------------------------------------------------------------------------
  await step('audit: records are shown and filtering by action narrows them', async () => {
    await ui.navTo('Audit Logs');
    await ui.waitRows('[data-testid=audit-row]', 3);
    const total = await page.locator('[data-testid=audit-row]').count();
    await page.selectOption('#audit-action', 'Login');
    await page.waitForFunction((t) => {
      const n = document.querySelectorAll('[data-testid=audit-row]').length;
      return n > 0 && n < t;
    }, total);
    const actions = await page.locator('[data-testid=audit-row] td:nth-child(3)').allTextContents();
    assert.ok(actions.every((a) => a.trim() === 'Login'), `the filter let other actions through: ${[...new Set(actions)]}`);
    await ui.shot('11-audit-filtered');
    await page.selectOption('#audit-action', '');
    await ui.waitRows('[data-testid=audit-row]', total);
  });

  await step('audit: Export CSV downloads a real CSV, and the export itself appears in the trail after Refresh', async () => {
    const [download] = await Promise.all([page.waitForEvent('download'), page.click('button:has-text("Export CSV")')]);
    assert.match(download.suggestedFilename(), /^audit-export-\d{4}-\d{2}-\d{2}\.csv$/);
    const lines = fs.readFileSync(await download.path(), 'utf8').trim().split(/\r?\n/);
    reporter.note(`CSV header: ${lines[0]} | data rows: ${lines.length - 1}`);
    assert.ok(lines.length > 3, 'the CSV should hold several records');
    assert.match(lines[0], /action/i);

    // The export's own audit record reaches the trail through the event bus a moment later; Refresh fetches it.
    await eventually(
      'the Export record to appear in the audit trail',
      async () => {
        await page.click('button:text-is("Refresh")');
        await page.waitForLoadState('networkidle');
        return page.evaluate(() => [...document.querySelectorAll('[data-testid=audit-row] td:nth-child(3)')].some((td) => td.textContent.trim() === 'Export'));
      },
      { timeoutMs: 30000, intervalMs: 1000 },
    );
    await ui.shot('11b-audit-after-export');
  });

  // ---- search (real Elasticsearch) -----------------------------------------------------------------------------------
  /**
   * Submits the search form and returns the titles once the page shows this search's answer. The previous results stay on
   * screen for a moment after submitting, so waiting for "a result" could read them: wait for the response to this query and
   * then for the page to show exactly what it returned.
   */
  const search = async (text, type = '') => {
    await page.selectOption('#search-type', type);
    await page.fill('#search-text', text);
    const [response] = await Promise.all([
      page.waitForResponse((r) => {
        const url = new URL(r.url());
        return r.request().method() === 'GET' && url.pathname === '/api/v1/search' && url.searchParams.get('q') === text && (url.searchParams.get('type') ?? '') === type;
      }),
      page.click('button[type=submit]'),
    ]);
    assert.equal(response.status(), 200, `searching for "${text}" answered ${response.status()}`);
    const titles = (await response.json()).map((item) => item.title);
    await page.waitForFunction((expected) => {
      const shown = [...document.querySelectorAll('[data-testid=result] h2')].map((heading) => heading.textContent.trim());
      const saysNone = document.querySelector('[data-testid=no-results]') !== null;
      return JSON.stringify(shown) === JSON.stringify(expected) && saysNone === (expected.length === 0);
    }, titles);
    return { titles, noResults: titles.length === 0 };
  };

  await step('search: the case is found by title, indexed from an event through RabbitMQ into Elasticsearch', async () => {
    await ui.navTo('Search');
    // The case was created a few minutes ago, but indexing is asynchronous, so wait rather than assume.
    const found = await eventually('the case to be searchable', async () => (await search('Roadrunner')).titles.some((t) => t.includes('Acme v. Roadrunner')), {
      timeoutMs: 90000,
      intervalMs: 2000,
    });
    assert.ok(found);
    await ui.shot('12-search-case');
  });

  await step('search: a typo still finds it (fuzzy matching), and the type filter narrows the results', async () => {
    assert.ok((await search('Roadrunnr')).titles.some((t) => t.includes('Acme v. Roadrunner')), 'a one-letter typo should still match');
    assert.ok((await search('Roadrunner', 'Case')).titles.some((t) => t.includes('Acme v. Roadrunner')), 'the Case filter should keep the case');
    const documents = await search('Roadrunner', 'Document');
    assert.ok(documents.noResults, `the Document filter should exclude the case, got: ${documents.titles}`);
  });

  await step('search: a document is found by its title', async () => {
    const found = await eventually('the document to be searchable', async () => (await search('Engagement', 'Document')).titles.some((t) => t.includes('Engagement letter')), {
      timeoutMs: 60000,
      intervalMs: 2000,
    });
    assert.ok(found);
  });

  await step('search: a term nothing matches says so', async () => {
    const result = await search('qzxwvutsrq');
    assert.ok(result.noResults, `expected no results, got: ${result.titles}`);
    assert.equal(await ui.text('[data-testid=no-results]'), 'No matches found.');
  });

  // ---- token refresh against the real Identity service ------------------------------------------------------------------
  await step('refresh: a 401 on one call triggers a real refresh (which rotates the refresh token) and the call is retried', async () => {
    const before = await page.evaluate(() => sessionStorage.getItem('lp.refreshToken'));
    let injected = false;
    await page.route('**/api/v1/cases', (route) => {
      if (!injected && route.request().method() === 'GET') {
        injected = true;
        return route.fulfill({ status: 401, headers: { 'access-control-allow-origin': '*' }, body: '' });
      }
      return route.continue();
    });
    await ui.navTo('Cases');
    await ui.waitRows('[data-testid=case-row]', 1);
    await page.unroute('**/api/v1/cases');
    const after = await page.evaluate(() => sessionStorage.getItem('lp.refreshToken'));
    assert.ok(injected, 'the 401 was never injected');
    assert.ok(before && after && before !== after, 'the refresh token should have been rotated');
    assert.ok(page.url().endsWith('/cases'), `the user was sent to ${page.url()}`);
  });

  // ---- sign-out ------------------------------------------------------------------------------------------------------
  await step('sign out clears the session and protects the pages again', async () => {
    await page.click('header button:has-text("Sign out")');
    await page.waitForURL(/\/login/);
    const stored = await page.evaluate(() => [sessionStorage.getItem('lp.accessToken'), sessionStorage.getItem('lp.refreshToken')]);
    assert.deepEqual(stored, [null, null], 'tokens were left in storage');
    await page.goto(`${config.portalUrl}/documents`);
    await page.waitForURL(/\/login\?returnUrl=%2Fdocuments/);
  });
}

module.exports = { adminFlow };
