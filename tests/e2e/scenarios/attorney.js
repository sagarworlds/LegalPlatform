'use strict';

const assert = require('node:assert/strict');
const config = require('../lib/config');

/** An attorney of the administrator's organization: fewer pages, the second workflow step is theirs to decide. */
async function attorneyFlow({ page, ui, reporter }) {
  const { step } = reporter;

  await step('attorney: signs in; the header shows the Attorney role and Audit Logs is not offered', async () => {
    await page.goto(`${config.portalUrl}/login`);
    await ui.signIn(config.attorney.email, config.attorney.password);
    await page.waitForURL(`${config.portalUrl}/dashboard`);
    assert.equal(await ui.text('[data-testid=user-roles]'), 'Attorney');
    assert.match(await ui.text('header'), /Ada Lovelace/);
    const nav = (await page.locator('nav a').allTextContents()).map((s) => s.trim());
    assert.ok(!nav.includes('Audit Logs'), `an attorney must not be offered Audit Logs, got: ${nav}`);
  });

  await step('attorney: typing /audit into the address bar lands on the dashboard', async () => {
    await page.goto(`${config.portalUrl}/audit`);
    await page.waitForURL(`${config.portalUrl}/dashboard`);
  });

  await step('attorney: sees the organization\'s case', async () => {
    await ui.navTo('Cases');
    await ui.waitRows('[data-testid=case-row]', 1);
    assert.match(await ui.text('[data-testid=case-row]'), /Acme v\. Roadrunner/);
  });

  await step('attorney: has the waiting Attorney step in "My tasks" and can approve it', async () => {
    await ui.navTo('Workflows');
    await ui.waitRows('[data-testid=workflow-row]', 1);
    const row = await ui.text('[data-testid=workflow-row]');
    assert.ok(row.includes('Attorney sign-off') && row.includes('your decision'), `workflow row: ${row}`);
    assert.equal(await page.locator('a:has-text("Manage templates")').count(), 0, 'template management must not be offered to an attorney');
    await page.locator('[data-testid=workflow-row]').first().click();
    await page.fill('#wf-comments', 'Signed off');
    await page.click('button:text-is("Approve")');
    await page.waitForFunction(() => document.querySelector('#wf-detail + .badge')?.textContent.trim() === 'Approved');
    await ui.shot('13-attorney-approved');
  });

  await step('attorney: the templates page is read-only and says why', async () => {
    await page.goto(`${config.portalUrl}/workflows/templates`);
    await page.locator('[data-testid=template]').waitFor();
    assert.match(await ui.text('main'), /Only administrators can create templates\./);
    assert.equal(await page.locator('#tpl-name').count(), 0, 'the create form must not be shown to an attorney');
  });

  await step('phone width: the navigation scrolls sideways and the page does not overflow', async () => {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(`${config.portalUrl}/cases`);
    await ui.waitRows('[data-testid=case-row]', 1);
    const overflows = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth);
    await ui.shot('14-phone-cases');
    assert.ok(!overflows, 'the page scrolls horizontally at 390px wide');
  });
}

module.exports = { attorneyFlow };
