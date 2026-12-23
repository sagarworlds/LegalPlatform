'use strict';

/** Resolves after the given number of milliseconds. */
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

/**
 * Calls the function until it returns a truthy value or the timeout passes. Used for things that happen asynchronously
 * behind the scenes (events travelling through RabbitMQ into another service's database or an Elasticsearch index).
 * Throws the last error, or a timeout error that names what was being waited for.
 */
async function eventually(description, fn, { timeoutMs = 30000, intervalMs = 1000 } = {}) {
  const deadline = Date.now() + timeoutMs;
  let lastError = null;
  for (;;) {
    try {
      const value = await fn();
      if (value) {
        return value;
      }
    } catch (error) {
      lastError = error;
    }
    if (Date.now() >= deadline) {
      throw new Error(`Timed out after ${timeoutMs} ms waiting for ${description}${lastError ? ` (last error: ${lastError.message})` : ''}`);
    }
    await sleep(intervalMs);
  }
}

module.exports = { sleep, eventually };
