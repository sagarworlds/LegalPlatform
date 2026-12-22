'use strict';

const path = require('node:path');
const config = require('./config');

/** Where each navigation link leads, so a click can wait for the router to arrive. */
const PATHS = {
  Dashboard: '/dashboard',
  Cases: '/cases',
  Documents: '/documents',
  Workflows: '/workflows',
  Search: '/search',
  Notifications: '/notifications',
  'Audit Logs': '/audit',
};

/** Helpers bound to one browser page (one signed-in user). */
function createUi(page) {
  /** The text of the first element matching the selector, whitespace collapsed. */
  const text = async (selector) => ((await page.locator(selector).first().textContent()) ?? '').replace(/\s+/g, ' ').trim();

  /** Waits until at least `count` elements match. */
  const waitRows = (selector, count) =>
    page.waitForFunction(([s, c]) => document.querySelectorAll(s).length >= c, [selector, count], { timeout: 20000 });

  /**
   * Clicks a navigation link and waits for the router to arrive. Waiting for the URL matters: for a single-page app the
   * click changes the address asynchronously (lazy route), and "network idle" alone can return before it has moved.
   */
  const navTo = async (label) => {
    await page.locator('nav a', { hasText: label }).click();
    await page.waitForURL(`${config.portalUrl}${PATHS[label]}`);
    await page.waitForLoadState('networkidle');
  };

  /** Fills the sign-in form and submits it. */
  const signIn = async (email, password) => {
    await page.fill('#email', email);
    await page.fill('#password', password);
    await page.click('button[type=submit]');
  };

  const shot = (name) => page.screenshot({ path: path.join(config.outDir, `${name}.png`), fullPage: true });

  return { text, waitRows, navTo, signIn, shot };
}

module.exports = { createUi, PATHS };
