'use strict';

const fs = require('node:fs');
const config = require('./config');
const api = require('./api');
const { sleep } = require('./sleep');

/** A gateway answer that means "the service behind this route is not up yet" (or the gateway is throttling): keep waiting. */
const NOT_READY = new Set([429, 502, 503, 504]);

/** How long one probe may take; a service that is not up can otherwise hang a probe until the gateway's own timeout. */
const PROBE_TIMEOUT_MS = 10000;

async function get(url, token) {
  const response = await fetch(url, { headers: token ? { Authorization: `Bearer ${token}` } : {}, signal: AbortSignal.timeout(PROBE_TIMEOUT_MS) });
  await response.arrayBuffer();
  return response.status;
}

/** Signal 0 delivers nothing; it only reports whether the process exists. */
function isRunning(pid) {
  try {
    process.kill(pid, 0);
    return true;
  } catch {
    return false;
  }
}

/**
 * The AppHost reports "Resource name/instance changed state: Starting -> FailedToStart" when a container or service cannot
 * start (an image that cannot be pulled, a missing setting). Nothing will change after that, so there is no point waiting.
 */
function failedResources(logFile) {
  if (!logFile || !fs.existsSync(logFile)) {
    return [];
  }
  const failures = fs.readFileSync(logFile, 'utf8').matchAll(/Resource ([\w.-]+)\/\S+ changed state: .*-> FailedToStart/g);
  return [...new Set([...failures].map((m) => m[1]))];
}

/**
 * Waits until the whole stack answers, and returns an administrator's access token.
 *
 * Probes are deliberately gentle: a few requests a second at most, because the gateway limits each client and this machine
 * is one client. A route counts as ready for any answer other than 502/503/504/429; an unauthenticated request that is
 * refused with 401 has still reached the service. The search service is probed with a real, authenticated query because it
 * answers 503 until Elasticsearch is reachable.
 */
async function waitForStack({ log = console.log } = {}) {
  const deadline = Date.now() + config.stackTimeoutMs;
  const status = new Map();
  let token = null;
  let searchReady = false;
  let mailReady = false;
  let gatewayReady = false;

  const pending = () => [
    ...(gatewayReady ? [] : ['gateway']),
    ...(token ? [] : ['identity login']),
    ...config.routes.filter((r) => !status.get(r.service)?.ready).map((r) => r.service),
    ...(searchReady ? [] : ['search (Elasticsearch)']),
    ...(mailReady ? [] : ['mailpit']),
  ];

  for (let attempt = 1; ; attempt++) {
    const failed = failedResources(config.stackLog);
    if (failed.length > 0) {
      throw new Error(`The AppHost could not start: ${failed.join(', ')}. Was still waiting for: ${pending().join(', ')}.`);
    }

    if (config.stackPid && !isRunning(config.stackPid)) {
      throw new Error(`The process running the stack (pid ${config.stackPid}) has exited; see its log. Was still waiting for: ${pending().join(', ')}.`);
    }

    try {
      gatewayReady = gatewayReady || (await get(`${config.gatewayUrl}/alive`)) === 200;
    } catch {
      /* gateway not listening yet */
    }

    if (gatewayReady && !token) {
      try {
        token = await api.login(config.admin.email, config.admin.password);
      } catch {
        /* identity (or its database) not ready, or the bootstrap administrator is not seeded yet */
      }
    }

    if (gatewayReady) {
      for (const route of config.routes) {
        if (status.get(route.service)?.ready) {
          continue;
        }
        try {
          const code = await get(`${config.gatewayUrl}${route.path}`, token ?? undefined);
          status.set(route.service, { ready: !NOT_READY.has(code), last: code });
        } catch (error) {
          status.set(route.service, { ready: false, last: error.message });
        }
        await sleep(300);
      }

      if (token && !searchReady) {
        try {
          searchReady = (await get(`${config.gatewayUrl}/api/v1/search?q=ready`, token)) === 200;
        } catch {
          /* not yet */
        }
      }
    }

    if (!mailReady) {
      try {
        mailReady = (await get(`${config.mailpitUrl}/api/v1/info`)) === 200;
      } catch {
        /* not yet */
      }
    }

    const waiting = pending();
    if (waiting.length === 0) {
      log(`stack ready after ${attempt} round(s)`);
      return token;
    }

    if (Date.now() >= deadline) {
      const detail = config.routes
        .filter((r) => !status.get(r.service)?.ready)
        .map((r) => `${r.service}=${status.get(r.service)?.last ?? 'no answer'}`)
        .join(', ');
      throw new Error(`The stack was not ready after ${config.stackTimeoutMs / 1000} s. Still waiting for: ${waiting.join(', ')}. Last answers: ${detail || 'none'}.`);
    }

    log(`waiting (round ${attempt}): ${waiting.join(', ')}`);
    await sleep(4000);
  }
}

module.exports = { waitForStack };
