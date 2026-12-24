'use strict';

const assert = require('node:assert/strict');
const api = require('../lib/api');
const config = require('../lib/config');
const { eventually } = require('../lib/sleep');

const NOBODY = '00000000-0000-0000-0000-000000000000';

/**
 * A client of the administrator's organization: they see the case that records them as its client, without the firm's
 * notes, and the documents they uploaded themselves. Everything else the organization holds stays out of their reach, in
 * the portal and at the API. Runs last, because it adds a case that the other sessions would also see.
 */
async function clientFlow({ page, ui, reporter, files, state }) {
  const { step } = reporter;
  const caseTitle = 'Coyote v. Acme Supplies';
  const documentTitle = 'Witness statement';

  await step('client: the firm opens a case for them and writes a note on it', async () => {
    const created = await api.request('POST', '/api/v1/cases', {
      token: state.adminToken,
      body: {
        title: caseTitle,
        description: 'Faulty equipment',
        caseNumber: 'CASE-2026-CLIENT',
        clientId: state.clientId,
        assignedLawyerId: state.attorneyId,
        deadline: null,
      },
    });
    assert.equal(created.status, 201, created.text);
    const note = await api.request('POST', `/api/v1/cases/${created.json.id}/notes`, {
      token: state.adminToken,
      body: { eventDescription: 'Privileged: settlement ceiling' },
    });
    assert.equal(note.status, 200, note.text);
  });

  await step('client: signs in, lands on their cases and is offered only what a client can open', async () => {
    await page.goto(`${config.portalUrl}/login`);
    await ui.signIn(config.client.email, config.client.password);
    await page.waitForURL(`${config.portalUrl}/cases`);
    const nav = (await page.locator('nav a').allTextContents()).map((s) => s.trim());
    assert.deepEqual(nav, ['Cases', 'Documents', 'Search', 'Notifications']);
  });

  await step("client: sees only their own case, without the firm's notes or a way to change it", async () => {
    await ui.waitRows('[data-testid=case-row]', 1);
    assert.equal(await page.locator('[data-testid=case-row]').count(), 1);
    assert.match(await ui.text('[data-testid=case-row]'), /Coyote v\. Acme Supplies/);
    await page.locator('[data-testid=case-row]').first().click();
    await page.locator('#timeline').waitFor();
    assert.doesNotMatch(await ui.text('main'), /Privileged|Case created/);
    assert.equal(await page.locator('#new-case, #case-note').count(), 0, 'a client must not be offered changes');
    await ui.shot('15-client-case');
  });

  await step('client: uploads a document and sees only their own', async () => {
    await ui.navTo('Documents');
    await page.locator('[data-testid=empty]').waitFor();
    await page.fill('#doc-title', documentTitle);
    await page.setInputFiles('#doc-file', files.nda.path);
    await page.click('button:text-is("Upload")');
    await ui.waitRows('[data-testid=document-row]', 1);
    assert.equal(await page.locator('[data-testid=document-row]').count(), 1);
    assert.match(await ui.text('[data-testid=document-row]'), /Witness statement/);
    await ui.shot('16-client-documents');
  });

  await step('client: workflows, the dashboard and other people\'s records are closed to them', async () => {
    for (const path of ['/workflows', '/dashboard']) {
      await page.goto(`${config.portalUrl}${path}`);
      await page.waitForURL(`${config.portalUrl}/cases`);
    }

    const token = await api.login(config.client.email, config.client.password);
    for (const path of ['/api/v1/workflows/instances', '/api/v1/reports/dashboard', '/api/v1/audit']) {
      const answer = await api.request('GET', path, { token });
      assert.equal(answer.status, 403, `${path} answered ${answer.status}: ${answer.text.slice(0, 200)}`);
    }
    const theirs = await api.request('GET', `/api/v1/cases/${state.caseId}`, { token });
    assert.equal(theirs.status, 404, "another client's case must not be found by its id");
  });

  await step("client: search finds their case and document, and nothing else of the firm's", async () => {
    await ui.navTo('Search');
    await eventually(
      "the client's case and document to be searchable",
      async () => (await ui.search('Coyote')).titles.includes(caseTitle) && (await ui.search('Witness')).titles.includes(documentTitle),
      { timeoutMs: 90000, intervalMs: 2000 },
    );
    assert.ok((await ui.search('Roadrunner')).noResults, "another client's case must not be found");
    assert.ok((await ui.search('Engagement')).noResults, "the firm's documents must not be found");
    await ui.shot('17-client-search');
  });

  await step("client: is notified only of what is addressed to them, not of the firm's internal work", async () => {
    const token = await api.login(config.client.email, config.client.password);
    const theirs = await api.request('GET', '/api/v1/notifications', { token });
    assert.equal(theirs.status, 200);
    assert.ok(theirs.json.every((n) => n.userId === state.clientId), theirs.text.slice(0, 300));

    const firms = await api.request('GET', '/api/v1/notifications', { token: state.adminToken });
    assert.ok(firms.json.some((n) => n.userId === NOBODY), 'there should be internal notices, or the check above proves nothing');
  });
}

module.exports = { clientFlow };
