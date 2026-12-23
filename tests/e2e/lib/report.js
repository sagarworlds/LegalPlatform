'use strict';

const fs = require('node:fs');
const path = require('node:path');
const config = require('./config');

/**
 * A response the scenario provokes on purpose (a wrong password, a duplicate case number, an injected 401). Anything else
 * that comes back with an error status, or any console error the page logs, fails the run: a portal that quietly shows
 * errors the scenario did not expect is broken even if every step "passed".
 */
function isAllowed(allowed, method, url, status) {
  const { pathname } = new URL(url);
  return allowed.some((a) => a.status === status && a.method === method && pathname === a.path);
}

/** Runs scenario steps one at a time, records each outcome, photographs failures, and decides the exit code. */
class Reporter {
  constructor(outDir) {
    this.outDir = outDir;
    this.results = [];
    this.notes = [];
    this.unexpected = [];
    this.page = null;
    this.step = this.step.bind(this);
    fs.mkdirSync(outDir, { recursive: true });
  }

  /** The page to photograph when a step fails; the scenario switches between users. */
  usePage(page) {
    this.page = page;
  }

  /** Something worth showing in the report that is not pass or fail (what a service answered, how many rows). */
  note(text) {
    this.notes.push(text);
    console.log(`      note: ${text}`);
  }

  /** Runs a step. Returns true when it passed, so a caller can stop when a step everything else depends on failed. */
  async step(name, fn) {
    const started = Date.now();
    try {
      await fn();
      this.results.push({ name, ok: true, ms: Date.now() - started });
      console.log(`PASS  ${name}`);
      return true;
    } catch (error) {
      const message = String(error?.message ?? error).split('\n')[0];
      this.results.push({ name, ok: false, ms: Date.now() - started, error: message });
      console.log(`FAIL  ${name}\n      ${message}`);
      if (this.page) {
        const file = path.join(this.outDir, `FAIL-${String(this.results.length).padStart(2, '0')}.png`);
        await this.page.screenshot({ path: file, fullPage: true }).catch(() => undefined);
      }
      return false;
    }
  }

  /** Records errors the scenario did not provoke: gateway responses with an error status and console errors. */
  watch(page, label, allowed) {
    page.on('pageerror', (error) => this.unexpected.push(`[${label}] uncaught error in the page: ${error.message}`));
    page.on('console', (message) => {
      // The browser logs every failed request as "Failed to load resource"; the response listener below judges those.
      if (message.type() === 'error' && !message.text().startsWith('Failed to load resource')) {
        this.unexpected.push(`[${label}] console error: ${message.text()}`);
      }
    });
    page.on('response', (response) => {
      const status = response.status();
      if (status >= 400 && response.url().startsWith(config.gatewayUrl) && !isAllowed(allowed, response.request().method(), response.url(), status)) {
        this.unexpected.push(`[${label}] ${response.request().method()} ${new URL(response.url()).pathname} answered ${status}`);
      }
    });
  }

  /** Prints the summary, writes report.json, and returns the process exit code. */
  finish() {
    if (this.unexpected.length > 0) {
      this.results.push({ name: 'the browser saw no errors the scenario did not provoke', ok: false, ms: 0, error: this.unexpected.join(' | ') });
    }

    const failed = this.results.filter((r) => !r.ok);
    console.log(`\n${this.results.length - failed.length}/${this.results.length} passed`);
    for (const item of failed) {
      console.log(`  FAILED: ${item.name}\n          ${item.error}`);
    }
    if (this.unexpected.length > 0) {
      console.log('\nUnexpected errors seen by the browser:');
      this.unexpected.forEach((u) => console.log(`  ${u}`));
    }

    fs.writeFileSync(path.join(this.outDir, 'report.json'), JSON.stringify({ results: this.results, notes: this.notes, unexpected: this.unexpected }, null, 2));
    return failed.length === 0 ? 0 : 1;
  }
}

module.exports = { Reporter };
