'use strict';

const assert = require('node:assert/strict');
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

  return { text, waitRows, navTo, signIn, shot, search };
}

module.exports = { createUi, PATHS };
